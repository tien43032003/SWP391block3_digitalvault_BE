namespace DigitalVault.BLL.DTOs.AuditLogs;

public class AuditLogDto
{
    public long LogId { get; set; }
    public int? UserId { get; set; }
    public string? UserFullName { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public int? EntityId { get; set; }
    public DateTime Timestamp { get; set; }
    public string? IpAddress { get; set; }
    public string Result { get; set; } = string.Empty;
}

public class AuditLogFilterDto
{
    public int? UserId { get; set; }
    public string? Action { get; set; }
    public string? EntityType { get; set; }
    public string? Result { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
