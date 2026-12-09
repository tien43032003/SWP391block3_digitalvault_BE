using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Security;

public static class RelationshipHelper
{
    public static readonly IReadOnlyList<string> AllowedRelationships =
    [
        "Spouse",
        "Parent",
        "Child",
        "Grandparent",
        "Sibling",
        "Grandchild",
        "GreatGrandparent",
        "UncleAunt",
        "NieceNephew",
        "Other"
    ];

    public static string NormalizeOrThrow(string? raw)
    {
        if (raw is null) return "Other";
        if (string.IsNullOrWhiteSpace(raw))
            throw new WorkflowException(400, "Mối quan hệ không hợp lệ.");

        var trimmed = raw.Trim();
        foreach (var allowed in AllowedRelationships)
        {
            if (string.Equals(trimmed, allowed, StringComparison.OrdinalIgnoreCase))
                return allowed;
        }

        throw new WorkflowException(400, "Mối quan hệ không hợp lệ. Các giá trị hợp lệ: Spouse, Parent, Child, Grandparent, Sibling, Grandchild, GreatGrandparent, UncleAunt, NieceNephew, Other.");
    }

    public static int GetTier(string? relationship) => relationship switch
    {
        "Spouse" or "Parent" or "Child" => 1,
        "Grandparent" or "Sibling" or "Grandchild" => 2,
        "GreatGrandparent" or "UncleAunt" or "NieceNephew" => 3,
        _ => 4
    };
}
