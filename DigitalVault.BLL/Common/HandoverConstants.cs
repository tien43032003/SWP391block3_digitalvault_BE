namespace DigitalVault.BLL.Common;

public static class RoleNames
{
    public const string User = "User";
    public const string Executor = "Executor";
    public const string Verifier = "Verifier";
    public const string Beneficiary = "Beneficiary";
    public const string Admin = "Admin";
}

public static class HandoverRequestStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string NeedMoreInfo = "Need_More_Info";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public static class LegalVerificationStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string NeedMoreInfo = "Need_More_Info";
}

public static class HandoverCaseStatuses
{
    public const string InProgress = "In_Progress";
    public const string Frozen = "Frozen";
    public const string Completed = "Completed";
}

public static class DisputeStatuses
{
    public const string Open = "Open";
    public const string Voting = "Voting";
    public const string Resolved = "Resolved";
    public const string Dismissed = "Dismissed";
}

public static class DisputeDecisions
{
    public const string SupportDispute = "Support_Dispute";
    public const string RejectDispute = "Reject_Dispute";
    public const string Abstain = "Abstain";
}

public static class ExecutorFeeTypes
{
    public const string None = "None";
    public const string Fixed = "Fixed";
    public const string Percentage = "Percentage";
}

public static class ExecutorRewardStatuses
{
    public const string Unpaid = "Unpaid";
    public const string Eligible = "Eligible";
    public const string Paid = "Paid";
}

public static class BeneficiaryReceiptStatuses
{
    public const string Confirmed = "Confirmed";
}

public static class AuditResults
{
    public const string Success = "Success";
    public const string Failed = "Failed";
    public const string Denied = "Denied";
}
