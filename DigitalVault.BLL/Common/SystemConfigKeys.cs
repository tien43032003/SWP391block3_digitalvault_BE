namespace DigitalVault.BLL.Common;

public static class SystemConfigKeys
{
    public const string StorageDefaultMaxBytes = "Storage.DefaultMaxBytes";
    public const string UploadMaxFileSizeBytes = "Upload.MaxFileSizeBytes";
    public const string UploadDefaultAllowedExtensions = "Upload.DefaultAllowedExtensions";
    public const string UploadDefaultAllowedMimeTypes = "Upload.DefaultAllowedMimeTypes";
    public const string CheckInDefaultFrequencyDays = "CheckIn.DefaultFrequencyDays";
    public const string CheckInDefaultGracePeriodDays = "CheckIn.DefaultGracePeriodDays";
    public const string CheckInMinFrequencyDays = "CheckIn.MinFrequencyDays";
    public const string CheckInMaxFrequencyDays = "CheckIn.MaxFrequencyDays";
    public const string HandoverMaxVaultsDefault = "Handover.MaxVaultsDefault";
}
