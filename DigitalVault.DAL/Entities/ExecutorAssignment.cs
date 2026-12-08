using System;
using System.Collections.Generic;

namespace DigitalVault.DAL.Entities;

public partial class ExecutorAssignment
{
    public int ExecutorAssignmentId { get; set; }

    public int VaultId { get; set; }

    public int ExecutorId { get; set; }

    public string Status { get; set; } = null!;

    public DateTime AssignedAt { get; set; }

    public bool CanSubmitHandover { get; set; } = true;

    public bool CanUploadDocuments { get; set; } = true;

    public string FeeType { get; set; } = "None";

    public decimal FeeAmount { get; set; }

    public string? RewardNote { get; set; }

    public string RewardStatus { get; set; } = "Unpaid";

    public DateTime? RespondedAt { get; set; }

    public virtual User Executor { get; set; } = null!;

    public virtual Vault Vault { get; set; } = null!;
}
