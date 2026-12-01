using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Notifications;

namespace DigitalVault.BLL.Services;

public interface INotificationService
{
    Task CreateNotificationAsync(int userId, int? handoverId, string type, string title, string message, CancellationToken cancellationToken = default);
    Task CreateNotificationsForUsersAsync(IEnumerable<int> userIds, int? handoverId, string type, string title, string message, CancellationToken cancellationToken = default);
    Task<PagedResultDto<NotificationDto>> GetMyNotificationsAsync(bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<UnreadCountDto> GetMyUnreadCountAsync(CancellationToken cancellationToken = default);
    Task<NotificationDto> MarkAsReadAsync(int notificationId, CancellationToken cancellationToken = default);
    Task MarkAllAsReadAsync(CancellationToken cancellationToken = default);
}
