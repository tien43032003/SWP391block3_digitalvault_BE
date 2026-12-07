using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DigitalVault.BLL.Configuration;
using DigitalVault.BLL.DTOs;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public sealed class VnPayService : IVnPayService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly TimeSpan PaymentLifetime = TimeSpan.FromMinutes(15);

    private readonly IVnPayPaymentRepository _repository;
    private readonly VnPayOptions _options;

    public VnPayService(IVnPayPaymentRepository repository, VnPayOptions options)
    {
        _repository = repository;
        _options = options;
    }

    public async Task<VnPayPaymentResponse> CreatePaymentAsync(
        CreateVnPayPaymentRequest request,
        string? clientIpAddress,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();

        if (!await _repository.IsActiveUserAsync(request.UserId, cancellationToken))
        {
            throw new VnPayServiceException((int)HttpStatusCode.NotFound, "Active user was not found.");
        }

        var plan = await _repository.GetActivePlanAsync(request.PlanId, cancellationToken);
        if (plan is null)
        {
            throw new VnPayServiceException((int)HttpStatusCode.NotFound, "Active subscription plan was not found.");
        }

        if (plan.Price <= 0 || decimal.Truncate(plan.Price) != plan.Price || plan.DurationDays <= 0)
        {
            throw new VnPayServiceException(
                (int)HttpStatusCode.BadRequest,
                "The selected plan must have a positive whole-number VND price and a positive duration.");
        }

        var reference = Guid.NewGuid().ToString("N");
        await _repository.CreatePendingPaymentAsync(request.UserId, plan, reference, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(PaymentLifetime);
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Amount"] = checked((long)(plan.Price * 100m)).ToString(CultureInfo.InvariantCulture),
            ["vnp_Command"] = "pay",
            ["vnp_CreateDate"] = now.ToOffset(VietnamOffset).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_ExpireDate"] = expiresAt.ToOffset(VietnamOffset).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_IpAddr"] = NormalizeIpAddress(clientIpAddress),
            ["vnp_Locale"] = "vn",
            ["vnp_OrderInfo"] = BuildOrderInfo(plan.PlanName),
            ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = _options.ReturnUrl,
            ["vnp_TmnCode"] = _options.TmnCode,
            ["vnp_TxnRef"] = reference,
            ["vnp_Version"] = "2.1.0"
        };

        var queryString = BuildQuery(parameters);
        var signature = Sign(queryString);
        var paymentUrl = $"{_options.PaymentUrl}?{queryString}&vnp_SecureHash={signature}";

        return new VnPayPaymentResponse(reference, plan.Price, "VND", paymentUrl, expiresAt);
    }

    public async Task<VnPayPaymentStatusResponse> HandleReturnAsync(
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        var callback = VerifyCallback(query);
        var payment = await GetMatchingPaymentAsync(callback, cancellationToken);
        if (payment is null)
        {
            throw new VnPayServiceException((int)HttpStatusCode.NotFound, "Payment transaction was not found.");
        }

        return new VnPayPaymentStatusResponse(
            callback.TransactionReference,
            payment.Status,
            payment.Amount,
            callback.ResponseCode);
    }

    public async Task<VnPayIpnResponse> HandleIpnAsync(
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        Callback callback;
        try
        {
            callback = VerifyCallback(query);
        }
        catch (VnPayCallbackException exception)
        {
            return new VnPayIpnResponse(exception.ResponseCode, exception.Message);
        }

        PaymentTransaction? payment;
        try
        {
            payment = await GetMatchingPaymentAsync(callback, cancellationToken, throwIfNotFound: false);
        }
        catch (VnPayCallbackException exception)
        {
            return new VnPayIpnResponse(exception.ResponseCode, exception.Message);
        }

        if (payment is null)
        {
            return new VnPayIpnResponse("01", "Order not found.");
        }

        if (payment.Status != "Pending")
        {
            return new VnPayIpnResponse("02", "Order has already been confirmed.");
        }

        var isSuccessful = callback.ResponseCode == "00" && callback.TransactionStatus == "00";
        var result = await _repository.ApplyCallbackAsync(
            callback.TransactionReference,
            isSuccessful,
            DateTime.UtcNow,
            cancellationToken);

        return result switch
        {
            PaymentCallbackApplyResult.NotFound => new VnPayIpnResponse("01", "Order not found."),
            PaymentCallbackApplyResult.AlreadyProcessed => new VnPayIpnResponse("02", "Order has already been confirmed."),
            _ => new VnPayIpnResponse("00", "Confirm Success.")
        };
    }

    private async Task<PaymentTransaction?> GetMatchingPaymentAsync(
        Callback callback,
        CancellationToken cancellationToken,
        bool throwIfNotFound = true)
    {
        var payment = await _repository.GetPaymentAsync(callback.TransactionReference, cancellationToken);
        if (payment is null)
        {
            if (throwIfNotFound)
            {
                throw new VnPayServiceException((int)HttpStatusCode.NotFound, "Payment transaction was not found.");
            }

            return null;
        }

        if (payment.PaymentMethod != "VNPay" ||
            checked((long)(payment.Amount * 100m)) != callback.Amount)
        {
            throw new VnPayCallbackException("04", "Payment amount does not match the order.");
        }

        return payment;
    }

    private Callback VerifyCallback(IReadOnlyDictionary<string, string> query)
    {
        EnsureConfigured();

        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in query)
        {
            if (item.Key.StartsWith("vnp_", StringComparison.Ordinal) &&
                item.Key is not "vnp_SecureHash" and not "vnp_SecureHashType")
            {
                values[item.Key] = item.Value;
            }
        }

        var providedHash = query.TryGetValue("vnp_SecureHash", out var hash) ? hash : null;
        if (string.IsNullOrWhiteSpace(providedHash) ||
            !FixedTimeHashEquals(Sign(BuildQuery(values)), providedHash))
        {
            throw new VnPayCallbackException("97", "Invalid callback signature.");
        }

        if (!values.TryGetValue("vnp_TmnCode", out var terminalCode) ||
            !string.Equals(terminalCode, _options.TmnCode, StringComparison.Ordinal) ||
            !values.TryGetValue("vnp_TxnRef", out var reference) ||
            reference.Length != 32 ||
            reference.Any(character => !char.IsAsciiLetterOrDigit(character)) ||
            !values.TryGetValue("vnp_Command", out var command) ||
            command != "pay" ||
            !values.TryGetValue("vnp_CurrCode", out var currency) ||
            currency != "VND" ||
            !values.TryGetValue("vnp_Amount", out var amountText) ||
            !long.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) ||
            amount <= 0 ||
            !values.TryGetValue("vnp_ResponseCode", out var responseCode) ||
            responseCode.Length != 2 ||
            responseCode.Any(character => !char.IsAsciiDigit(character)) ||
            !values.TryGetValue("vnp_TransactionStatus", out var transactionStatus) ||
            transactionStatus.Length != 2 ||
            transactionStatus.Any(character => !char.IsAsciiDigit(character)))
        {
            throw new VnPayCallbackException("97", "Incomplete or invalid callback parameters.");
        }

        return new Callback(reference, amount, responseCode, transactionStatus);
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.TmnCode) ||
            _options.TmnCode.Length != 8 ||
            _options.TmnCode.Any(character => !char.IsAsciiLetterOrDigit(character)) ||
            string.IsNullOrWhiteSpace(_options.HashSecret) ||
            !IsHttpsUrl(_options.PaymentUrl) ||
            !IsHttpsUrl(_options.ReturnUrl))
        {
            throw new VnPayServiceException(
                (int)HttpStatusCode.ServiceUnavailable,
                "VNPAY is not configured. Set VnPay:TmnCode, VnPay:HashSecret, and VnPay:ReturnUrl.");
        }
    }

    private string Sign(string data)
        => Convert.ToHexString(HMACSHA512.HashData(
            Encoding.UTF8.GetBytes(_options.HashSecret),
            Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    private static bool FixedTimeHashEquals(string expected, string actual)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(expected),
                Convert.FromHexString(actual));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string BuildQuery(IEnumerable<KeyValuePair<string, string>> parameters)
        => string.Join("&", parameters.Select(parameter =>
            $"{WebUtility.UrlEncode(parameter.Key)}={WebUtility.UrlEncode(parameter.Value)}"));

    private static string BuildOrderInfo(string planName)
    {
        var normalized = planName.Normalize(NormalizationForm.FormD);
        var asciiName = new string(normalized
            .Where(character =>
                CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark &&
                (char.IsAsciiLetterOrDigit(character) || char.IsWhiteSpace(character)))
            .ToArray());
        var words = string.Join(' ', asciiName.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var orderInfo = string.IsNullOrWhiteSpace(words) ? "DigitalVault subscription" : $"DigitalVault {words}";
        return orderInfo.Length <= 255 ? orderInfo : orderInfo[..255];
    }

    private static string NormalizeIpAddress(string? ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out var address))
        {
            return "127.0.0.1";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.AddressFamily != AddressFamily.InterNetwork)
        {
            return "127.0.0.1";
        }

        var normalized = address.ToString();
        return normalized.Length <= 45 ? normalized : "127.0.0.1";
    }

    private static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private sealed record Callback(
        string TransactionReference,
        long Amount,
        string ResponseCode,
        string TransactionStatus);
}

public sealed class VnPayServiceException : Exception
{
    public VnPayServiceException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}

public sealed class VnPayCallbackException : Exception
{
    public VnPayCallbackException(string responseCode, string message) : base(message)
    {
        ResponseCode = responseCode;
    }

    public string ResponseCode { get; }
}
