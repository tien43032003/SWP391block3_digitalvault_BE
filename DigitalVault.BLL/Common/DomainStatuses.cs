namespace DigitalVault.BLL.Common;

public static class DomainStatuses
{
    public static class User
    {
        public const string Active = "Active";
    }

    public static class Role
    {
        public const string Admin = "Admin";
        public const string Owner = "Owner";
        public const string Executor = "Executor";
        public const string Beneficiary = "Beneficiary";
        public const string LegalVerifier = "LegalVerifier";
    }

    public static class Vault
    {
        public const string Active = "Active";
        public const string Closed = "Closed";
    }

    public static class Asset
    {
        public const string Active = "Active";
        public const string Revoked = "Revoked";
    }

    public static class Assignment
    {
        public const string Active = "Active";
        public const string Revoked = "Revoked";
    }

    public static class Document
    {
        public const string Active = "Active";
        public const string Revoked = "Revoked";
    }

    public static class EncryptionKey
    {
        public const string Active = "Active";
        public const string Revoked = "Revoked";
    }

    public static class ExecutorAssignment
    {
        public const string Pending = "Pending";
        public const string Accepted = "Accepted";
        public const string Declined = "Declined";
        public const string Active = "Active";
        public const string AutoAssigned = "AutoAssigned";
        public const string Revoked = "Revoked";
    }

    public static class HandoverRequest
    {
        public const string Draft = "Draft";
        public const string Submitted = "Submitted";
        public const string InProgress = "In_Progress";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";
    }

    public static class HandoverCase
    {
        public const string InProgress = "In_Progress";
        public const string Frozen = "Frozen";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";
    }
}
