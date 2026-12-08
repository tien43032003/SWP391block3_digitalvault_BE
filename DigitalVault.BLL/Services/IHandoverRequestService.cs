using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IHandoverRequestService
{
    Task<IReadOnlyList<HandoverRequestDto>> GetMyRequestsAsync(int? vaultId, string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequestDto> GetByIdAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverRequestDto> CreateDraftAsync(CreateHandoverRequestDto dto, CancellationToken cancellationToken = default);
    Task<HandoverRequestDto> CancelAsync(int requestId, CancellationToken cancellationToken = default);
}
