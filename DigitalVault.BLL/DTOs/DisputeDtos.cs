using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace DigitalVault.BLL.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateDisputeInput
{
    [Required, StringLength(2000, MinimumLength = 1)]
    public string Reason { get; init; } = null!;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ResolveDisputeInput
{
    [Required]
    public string Status { get; init; } = null!;

    [Required, StringLength(2000, MinimumLength = 1)]
    public string Resolution { get; init; } = null!;
}

public sealed record DisputeCoOwnerDto(
    string FullName,
    string Relationship,
    int Tier);

public sealed record DisputeDto(
    int DisputeId,
    int RequestId,
    int AssetId,
    string AssetName,
    string RaisedByName,
    string Relationship,
    int Tier,
    string Reason,
    string Status,
    string? Resolution,
    DateTime CreatedAt,
    DateTime DueAt,
    IReadOnlyList<DisputeCoOwnerDto> CoOwners);
