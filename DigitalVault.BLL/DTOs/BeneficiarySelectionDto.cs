using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace DigitalVault.BLL.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AssignBeneficiaryInput
{
    [Required, EmailAddress, StringLength(150)] public string Email { get; init; } = null!;
    public string? Relationship { get; init; }
    public decimal? Allocation { get; init; }
}
