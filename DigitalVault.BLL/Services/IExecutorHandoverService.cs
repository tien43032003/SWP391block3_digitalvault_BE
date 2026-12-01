using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Handover;

namespace DigitalVault.BLL.Services;

public interface IExecutorHandoverService
{
    Task<List<HandoverRequestSummaryDto>> GetMyRequestsAsync(string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> GetMyRequestDetailAsync(int requestId, CancellationToken cancellationToken = default);
    Task<List<HandoverDocumentDto>> GetDocumentsAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverDocumentDto> UploadDocumentAsync(int requestId, Stream fileStream, string fileName, bool encrypt, CancellationToken cancellationToken = default);
    Task<FileDownloadDto> DownloadDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default);
    Task DeleteDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default);
    Task<HandoverRequestDetailDto> SubmitRequestAsync(int requestId, CancellationToken cancellationToken = default);
}
