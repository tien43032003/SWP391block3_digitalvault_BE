using DigitalVault.BLL.DTOs;
namespace DigitalVault.BLL.Services;

public interface IBeneficiaryService
{
    Task<PageDto<CaseDto>> Cases(int user, string session, int page, int size, CancellationToken ct);
    Task<CaseDto> Detail(int user, string session, int id, CancellationToken ct);
    Task<IReadOnlyList<DocumentDto>> Documents(int user, string session, int id, CancellationToken ct);
    Task<DocumentContent> Document(int user, string session, int id, int document, CancellationToken ct);
    Task<DocumentDeliveryDto> DeliverDocument(int user, string session, int id, int document, CancellationToken ct);
    Task<ReceiptDto> Receipt(int user, string session, int id, CancellationToken ct);
    Task<ReceiptDto> Confirm(int user, string session, int id, ReceiptInput input, UploadFile file, byte[]? signature, CancellationToken ct);
    Task<HandoverCertificateDto> Certificate(int user, string session, int id, CancellationToken ct);
    Task<DisputeDto> CreateDispute(int user, string session, int id, CreateDisputeInput input, CancellationToken ct);
    Task<IReadOnlyList<DisputeDto>> Disputes(int user, string session, int id, CancellationToken ct);
}