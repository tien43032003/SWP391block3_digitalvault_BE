using System;

namespace DigitalVault.DAL.Entities;

public partial class DisputeVote
{
    public int VoteId { get; set; }

    public int DisputeId { get; set; }

    public int VoterId { get; set; }

    public string Decision { get; set; } = null!;

    public string? Comment { get; set; }

    public DateTime VotedAt { get; set; }

    public virtual HandoverDispute Dispute { get; set; } = null!;

    public virtual User Voter { get; set; } = null!;
}
