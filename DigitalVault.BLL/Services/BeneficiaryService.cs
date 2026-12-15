using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
namespace DigitalVault.BLL.Services;
// Replaces the unconnected EF/placeholder implementation with guarded repository-backed workflows.
public sealed class BeneficiaryService(ManagementService management, OtpService otp) : IBeneficiaryService
{
    public Task<PageDto<CaseDto>> Cases(int user, string session, int page, int size, CancellationToken ct)
    {
        otp.RequireVerified(session);
        return management.Cases(user, page, size, ct);
    }
    public Task<CaseDto> Detail(int user, string session, int id, CancellationToken ct) { otp.RequireVerified(session); return management.CaseDetail(user, id, ct); }
    public Task<IReadOnlyList<DocumentDto>> Documents(int user, string session, int id, CancellationToken ct) { otp.RequireVerified(session); return management.CaseDocuments(user, id, ct); }
    public Task<DocumentContent> Document(int user, string session, int id, int document, CancellationToken ct) { otp.RequireVerified(session); return management.CaseDocument(user, id, document, ct); }
    public Task<DocumentDeliveryDto> DeliverDocument(int user, string session, int id, int document, CancellationToken ct) { otp.RequireVerified(session); return management.DeliverCaseDocument(user, id, document, ct); }
    public Task<ReceiptDto> Receipt(int user, string session, int id, CancellationToken ct) { otp.RequireVerified(session); return management.Receipt(user, id, ct); }
    public Task<ReceiptDto> Confirm(int user, string session, int id, ReceiptInput input, UploadFile file, byte[]? signature, CancellationToken ct) { otp.RequireVerified(session); return management.ConfirmReceipt(user, id, input, file, signature, ct); }
    public Task<HandoverCertificateDto> Certificate(int user, string session, int id, CancellationToken ct) { otp.RequireVerified(session); return management.CaseCertificate(user, id, ct); }
    public Task<DisputeDto> CreateDispute(int user, string session, int id, CreateDisputeInput input, CancellationToken ct) { otp.RequireVerified(session); return management.CreateDispute(user, id, input, ct); }
    public Task<IReadOnlyList<DisputeDto>> Disputes(int user, string session, int id, CancellationToken ct) { otp.RequireVerified(session); return management.CaseDisputes(user, id, ct); }
}