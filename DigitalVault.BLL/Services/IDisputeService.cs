using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IDisputeService
{
    Task<List<HandoverDisputeDto>> GetByRequestIdAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverDisputeDto> RaiseDisputeAsync(int requestId, CreateDisputeRequestDto dto, CancellationToken cancellationToken = default);
    Task<HandoverDisputeDto> CastVoteAsync(int disputeId, CastDisputeVoteRequestDto dto, CancellationToken cancellationToken = default);
    Task<HandoverDisputeDto> ResolveDisputeAsync(int disputeId, ResolveDisputeRequestDto dto, CancellationToken cancellationToken = default);
}
