using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IVnPayService
{
    Task<VnPayPaymentResponse> CreatePaymentAsync(
        CreateVnPayPaymentRequest request,
        string? clientIpAddress,
        CancellationToken cancellationToken);

    Task<VnPayPaymentStatusResponse> HandleReturnAsync(
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken);

    Task<VnPayIpnResponse> HandleIpnAsync(
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken);
}
