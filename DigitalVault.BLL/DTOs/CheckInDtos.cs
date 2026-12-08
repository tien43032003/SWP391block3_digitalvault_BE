using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CheckInStatusDto
{
    public int CheckId { get; set; }
    public int UserId { get; set; }
    public int FrequencyDays { get; set; }
    public int GracePeriodDays { get; set; }
    public DateTime LastPingAt { get; set; }
    public DateTime NextPingDue { get; set; }
    public DateTime GraceDeadline { get; set; }
    public string Status { get; set; } = null!;
    public int MissedCount { get; set; }
    public bool IsOverdue { get; set; }
    public bool IsInGracePeriod { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class CheckInPingResponseDto : CheckInStatusDto
{
    public string Message { get; set; } = string.Empty;
}

public class UpdateCheckInConfigDto
{
    [Range(1, 365, ErrorMessage = "Chu kỳ check-in phải từ 1 đến 365 ngày.")]
    public int FrequencyDays { get; set; }

    [Range(1, 90, ErrorMessage = "Thời gian ân hạn phải từ 1 đến 90 ngày.")]
    public int GracePeriodDays { get; set; }
}
