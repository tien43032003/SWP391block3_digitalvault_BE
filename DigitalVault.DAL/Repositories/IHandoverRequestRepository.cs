using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigitalVault.DAL.Repositories;

public interface IHandoverRequestRepository
{
    Task<List<HandoverRequest>> GetByExecutorIdAsync(int executorId, string? status, CancellationToken cancellationToken = default);
    Task<List<HandoverRequest>> GetByStatusAsync(string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequest?> GetByIdWithDetailsAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverDocument?> GetDocumentByIdAsync(int requestId, int documentId, CancellationToken cancellationToken = default);
    Task AddDocumentAsync(HandoverDocument document, CancellationToken cancellationToken = default);
    void RemoveDocument(HandoverDocument document);
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
