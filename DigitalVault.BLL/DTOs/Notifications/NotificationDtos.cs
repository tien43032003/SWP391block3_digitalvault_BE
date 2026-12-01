namespace DigitalVault.BLL.DTOs.Notifications;

public class NotificationDto
{
    public int NotificationId { get; set; }
    public int? HandoverId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UnreadCountDto
{
    public int UnreadCount { get; set; }
}
