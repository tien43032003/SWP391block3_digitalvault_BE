namespace DigitalVault.DAL.Entities;

public class Dispute
{
    public int DisputeId { get; set; }

    public int RequestId { get; set; }

    public int AssetId { get; set; }

    public int RaisedBy { get; set; }

    public string Reason { get; set; } = null!;

    public string Status { get; set; } = "Open";

    public string? Resolution { get; set; }

    public int? ResolvedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public virtual HandoverRequest Request { get; set; } = null!;

    public virtual DigitalAsset Asset { get; set; } = null!;

    public virtual User RaisedByNavigation { get; set; } = null!;

    public virtual User? ResolvedByNavigation { get; set; }
}
