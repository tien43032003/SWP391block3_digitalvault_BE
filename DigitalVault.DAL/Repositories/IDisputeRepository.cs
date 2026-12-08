using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IDisputeRepository
{
    Task<List<HandoverDispute>> GetByRequestIdAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverDispute?> GetByIdWithDetailsAsync(int disputeId, CancellationToken cancellationToken = default);
    Task<bool> HasOpenDisputeForRequestAsync(int requestId, CancellationToken cancellationToken = default);
    Task<bool> HasOtherOpenDisputeForCaseAsync(int handoverId, int excludeDisputeId, CancellationToken cancellationToken = default);
    Task<bool> HasUserVotedAsync(int disputeId, int userId, CancellationToken cancellationToken = default);
    Task AddAsync(HandoverDispute dispute, CancellationToken cancellationToken = default);
    Task AddVoteAsync(DisputeVote vote, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
