using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace DigitalVault.BLL.DTOs;

/// <summary>Request to start a VNPAY payment for a subscription plan.</summary>
public sealed record CreateVnPayPaymentRequest
{
    /// <summary>User receiving the subscription. Demo-only until API authentication is added.</summary>
    [Range(1, int.MaxValue)]
    public int UserId { get; init; }

    /// <summary>Active plan to purchase. The amount is read from the database.</summary>
    [Range(1, int.MaxValue)]
    public int PlanId { get; init; }
}

/// <summary>VNPAY payment URL and pending transaction details.</summary>
public sealed record VnPayPaymentResponse(
    string TransactionReference,
    decimal Amount,
    string Currency,
    string PaymentUrl,
    DateTimeOffset ExpiresAt);

/// <summary>Verified status for a VNPAY transaction.</summary>
public sealed record VnPayPaymentStatusResponse(
    string TransactionReference,
    string Status,
    decimal Amount,
    string GatewayResponseCode);

/// <summary>Standard response returned to VNPAY for an IPN notification.</summary>
public sealed record VnPayIpnResponse(
    [property: JsonPropertyName("RspCode")] string RspCode,
    [property: JsonPropertyName("Message")] string Message);
