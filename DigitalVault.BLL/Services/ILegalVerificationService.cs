using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Handover;

namespace DigitalVault.BLL.Services;

public interface ILegalVerificationService
{
    Task<List<HandoverRequestSummaryDto>> GetQueueAsync(string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> GetRequestDetailAsync(int requestId, CancellationToken cancellationToken = default);
    Task<FileDownloadDto> DownloadDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> ApproveAsync(int requestId, ApproveHandoverRequestDto dto, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> RejectAsync(int requestId, LegalDecisionCommentDto dto, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> RequestAdditionalInfoAsync(int requestId, LegalDecisionCommentDto dto, CancellationToken cancellationToken = default);
}
