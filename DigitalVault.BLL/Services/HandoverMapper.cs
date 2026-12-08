using DigitalVault.BLL.DTOs.Handover;
using DigitalVault.DAL.Entities;

namespace DigitalVault.BLL.Services;

internal static class HandoverMapper
{
    public static HandoverRequestSummaryDto ToSummaryDto(HandoverRequest r) => new()
    {
        RequestId = r.RequestId,
        VaultId = r.VaultId,
        VaultName = r.Vault?.VaultName ?? string.Empty,
        ExecutorId = r.ExecutorId,
        ExecutorName = r.Executor?.FullName ?? string.Empty,
        TriggeredByCheckId = r.TriggeredByCheckId,
        RequestType = r.RequestType,
        Status = r.Status,
        DocumentCount = r.HandoverDocuments.Count,
        InitiatedAt = r.InitiatedAt,
        SubmittedAt = r.SubmittedAt,
        CompletedAt = r.CompletedAt
    };

    public static HandoverRequestDetailDto ToDetailDto(HandoverRequest r) => new()
    {
        RequestId = r.RequestId,
        VaultId = r.VaultId,
        VaultName = r.Vault?.VaultName ?? string.Empty,
        OwnerName = r.Vault?.Owner?.FullName ?? string.Empty,
        ExecutorId = r.ExecutorId,
        ExecutorName = r.Executor?.FullName ?? string.Empty,
        TriggeredByCheckId = r.TriggeredByCheckId,
        RequestType = r.RequestType,
        Status = r.Status,
        DocumentCount = r.HandoverDocuments.Count,
        InitiatedAt = r.InitiatedAt,
        SubmittedAt = r.SubmittedAt,
        CompletedAt = r.CompletedAt,
        Documents = r.HandoverDocuments
            .OrderByDescending(d => d.CreatedAt)
            .Select(ToDocumentDto)
            .ToList(),
        Verifications = r.LegalVerifications
            .OrderByDescending(v => v.SubmittedAt)
            .Select(v => new LegalVerificationDto
            {
                VerificationId = v.VerificationId,
                RequestId = v.RequestId,
                VerifierId = v.VerifierId,
                VerifierName = v.Verifier?.FullName ?? string.Empty,
                Status = v.Status,
                Comment = v.Comment,
                SubmittedAt = v.SubmittedAt,
                ReviewedAt = v.ReviewedAt
            })
            .ToList(),
        Cases = r.HandoverCases
            .OrderBy(c => c.HandoverId)
            .Select(c => new HandoverCaseSummaryDto
            {
                HandoverId = c.HandoverId,
                RequestId = c.RequestId,
                AssignmentId = c.AssignmentId,
                BeneficiaryId = c.Assignment?.BeneficiaryId ?? 0,
                BeneficiaryName = c.Assignment?.Beneficiary?.FullName ?? string.Empty,
                Status = c.Status,
                CompletedAt = c.CompletedAt
            })
            .ToList()
    };

    public static HandoverDocumentDto ToDocumentDto(HandoverDocument d) => new()
    {
        HandoverDocumentId = d.HandoverDocumentId,
        RequestId = d.RequestId,
        FileName = d.FileName,
        FileType = d.FileType,
        FileHash = d.FileHash,
        IsEncrypted = d.IsEncrypted,
        UploadedBy = d.UploadedBy,
        CreatedAt = d.CreatedAt,
        UpdatedAt = d.UpdatedAt
    };
}
