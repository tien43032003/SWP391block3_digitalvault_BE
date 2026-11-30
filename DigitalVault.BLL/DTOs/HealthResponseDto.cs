namespace DigitalVault.BLL.DTOs;

public class HealthResponseDto
{
    public string Status { get; set; } = string.Empty;
    public bool DatabaseConnected { get; set; }
    public DateTime CheckedAt { get; set; }
}
