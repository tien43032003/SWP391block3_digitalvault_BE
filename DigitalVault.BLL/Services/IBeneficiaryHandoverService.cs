using DigitalVault.BLL.DTOs.Beneficiary;
using DigitalVault.BLL.DTOs.Common;

namespace DigitalVault.BLL.Services;

public interface IBeneficiaryHandoverService
{
    Task<List<BeneficiaryCaseSummaryDto>> GetMyCasesAsync(CancellationToken cancellationToken = default);
    Task<OtpRequestResponseDto> RequestOtpAsync(int handoverId, CancellationToken cancellationToken = default);
    Task<OtpVerifyResponseDto> VerifyOtpAsync(int handoverId, OtpVerifyRequestDto dto, CancellationToken cancellationToken = default);
    Task<BeneficiaryInheritanceDto> GetInheritanceAsync(int handoverId, CancellationToken cancellationToken = default);
    Task<FileDownloadDto> DownloadAssetDocumentAsync(int handoverId, int documentId, CancellationToken cancellationToken = default);
    Task<DocumentIntegrityResultDto> VerifyAssetDocumentIntegrityAsync(int handoverId, int documentId, CancellationToken cancellationToken = default);
    Task<BeneficiaryReceiptDto> ConfirmReceiptAsync(int handoverId, ConfirmReceiptRequestDto dto, CancellationToken cancellationToken = default);
}
