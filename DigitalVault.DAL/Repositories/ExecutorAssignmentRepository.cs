using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class ExecutorAssignmentRepository : IExecutorAssignmentRepository
{
    private readonly DigitalVaultDbContext _context;

    public ExecutorAssignmentRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<List<ExecutorAssignment>> GetByExecutorIdAsync(int executorId, CancellationToken cancellationToken = default)
        => _context.ExecutorAssignments
            .AsNoTracking()
            .Include(ea => ea.Vault)
                .ThenInclude(v => v.Owner)
            .Include(ea => ea.Executor)
            .Where(ea => ea.ExecutorId == executorId)
            .OrderByDescending(ea => ea.AssignedAt)
            .ToListAsync(cancellationToken);

    public Task<ExecutorAssignment?> GetByIdWithDetailsAsync(int assignmentId, CancellationToken cancellationToken = default)
        => _context.ExecutorAssignments
            .Include(ea => ea.Vault)
                .ThenInclude(v => v.Owner)
            .Include(ea => ea.Executor)
            .FirstOrDefaultAsync(ea => ea.ExecutorAssignmentId == assignmentId, cancellationToken);

    public Task<ExecutorAssignment?> GetLatestForVaultExecutorAsync(int vaultId, int executorId, CancellationToken cancellationToken = default)
        => _context.ExecutorAssignments
            .Where(ea => ea.VaultId == vaultId && ea.ExecutorId == executorId && ea.Status != "Revoked" && ea.Status != "Declined")
            .OrderByDescending(ea => ea.AssignedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
