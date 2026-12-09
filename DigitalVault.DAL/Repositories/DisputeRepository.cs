using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class DisputeRepository : IDisputeRepository
{
    private readonly DigitalVaultDbContext _context;

    public DisputeRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<List<HandoverDispute>> GetByRequestIdAsync(int requestId, CancellationToken cancellationToken = default)
        => _context.HandoverDisputes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.RaisedByNavigation)
            .Include(d => d.ResolvedByNavigation)
            .Include(d => d.Request)
                .ThenInclude(r => r.HandoverCases)
                    .ThenInclude(hc => hc.Assignment)
                        .ThenInclude(a => a.Beneficiary)
            .Include(d => d.DisputeVotes)
                .ThenInclude(v => v.Voter)
            .Where(d => d.RequestId == requestId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<HandoverDispute?> GetByIdWithDetailsAsync(int disputeId, CancellationToken cancellationToken = default)
        => _context.HandoverDisputes
            .Include(d => d.RaisedByNavigation)
            .Include(d => d.ResolvedByNavigation)
            .Include(d => d.Handover)
                .ThenInclude(h => h!.Assignment)
            .Include(d => d.Request)
                .ThenInclude(r => r.Vault)
                    .ThenInclude(v => v.Owner)
            .Include(d => d.Request)
                .ThenInclude(r => r.HandoverCases)
                    .ThenInclude(hc => hc.Assignment)
                        .ThenInclude(a => a.Beneficiary)
            .Include(d => d.DisputeVotes)
                .ThenInclude(v => v.Voter)
            .FirstOrDefaultAsync(d => d.DisputeId == disputeId, cancellationToken);

    public Task<bool> HasOpenDisputeForRequestAsync(int requestId, CancellationToken cancellationToken = default)
        => _context.HandoverDisputes
            .AsNoTracking()
            .AnyAsync(d => d.RequestId == requestId && (d.Status == "Open" || d.Status == "Voting"), cancellationToken);

    public Task<bool> HasOtherOpenDisputeForCaseAsync(int handoverId, int excludeDisputeId, CancellationToken cancellationToken = default)
        => _context.HandoverDisputes
            .AsNoTracking()
            .AnyAsync(
                d => d.DisputeId != excludeDisputeId
                     && (d.Status == "Open" || d.Status == "Voting")
                     && (d.HandoverId == handoverId || d.HandoverId == null && d.Request.HandoverCases.Any(hc => hc.HandoverId == handoverId)),
                cancellationToken);

    public Task<bool> HasUserVotedAsync(int disputeId, int userId, CancellationToken cancellationToken = default)
        => _context.DisputeVotes
            .AsNoTracking()
            .AnyAsync(v => v.DisputeId == disputeId && v.VoterId == userId, cancellationToken);

    public async Task AddAsync(HandoverDispute dispute, CancellationToken cancellationToken = default)
        => await _context.HandoverDisputes.AddAsync(dispute, cancellationToken);

    public async Task AddVoteAsync(DisputeVote vote, CancellationToken cancellationToken = default)
        => await _context.DisputeVotes.AddAsync(vote, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
