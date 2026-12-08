using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigitalVault.DAL.Repositories;

public interface IBeneficiaryHandoverRepository
{
    Task<List<HandoverCase>> GetCasesByBeneficiaryIdAsync(int beneficiaryId, CancellationToken cancellationToken = default);
    Task<HandoverCase?> GetCaseByIdWithDetailsAsync(int handoverId, CancellationToken cancellationToken = default);
    Task<AssetDocument?> GetAssetDocumentForCaseAsync(int handoverId, int documentId, CancellationToken cancellationToken = default);
    Task<bool> HasReceiptAsync(int handoverId, int beneficiaryId, CancellationToken cancellationToken = default);
    Task AddReceiptAsync(BeneficiaryReceipt receipt, CancellationToken cancellationToken = default);
    Task<bool> AreAllCasesCompletedForRequestAsync(int requestId, CancellationToken cancellationToken = default);
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
