using System;
using System.Collections.Generic;

namespace DigitalVault.DAL.Entities;

public partial class HandoverDispute
{
    public int DisputeId { get; set; }

    public int RequestId { get; set; }

    public int? HandoverId { get; set; }

    public int RaisedBy { get; set; }

    public string DisputeType { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public string Status { get; set; } = null!;

    public string? ResolutionNote { get; set; }

    public int? ResolvedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public virtual HandoverCase? Handover { get; set; }

    public virtual User RaisedByNavigation { get; set; } = null!;

    public virtual HandoverRequest Request { get; set; } = null!;

    public virtual User? ResolvedByNavigation { get; set; }

    public virtual ICollection<DisputeVote> DisputeVotes { get; set; } = new List<DisputeVote>();
}
