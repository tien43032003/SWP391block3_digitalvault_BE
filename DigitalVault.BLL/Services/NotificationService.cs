using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Notifications;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class NotificationService : INotificationService
{
    private readonly INotificationRepository _notificationRepository;
    private readonly ICurrentUserService _currentUserService;

    public NotificationService(
        INotificationRepository notificationRepository,
        ICurrentUserService currentUserService)
    {
        _notificationRepository = notificationRepository;
        _currentUserService = currentUserService;
    }

    public Task CreateNotificationAsync(
        int userId,
        int? handoverId,
        string type,
        string title,
        string message,
        CancellationToken cancellationToken = default)
        => CreateNotificationsForUsersAsync([userId], handoverId, type, title, message, cancellationToken);

    public async Task CreateNotificationsForUsersAsync(
        IEnumerable<int> userIds,
        int? handoverId,
        string type,
        string title,
        string message,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = userIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var notifications = distinctIds.Select(uid => new Notification
        {
            UserId = uid,
            HandoverId = handoverId,
            Type = type,
            Title = title,
            Message = message,
            IsRead = false,
            CreatedAt = now
        }).ToList();

        await _notificationRepository.AddRangeAsync(notifications, cancellationToken);
        await _notificationRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task<PagedResultDto<NotificationDto>> GetMyNotificationsAsync(
        bool unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var (items, totalCount) = await _notificationRepository.GetByUserIdAsync(
            userId,
            unreadOnly,
            safePage,
            safePageSize,
            cancellationToken);

        return new PagedResultDto<NotificationDto>
        {
            Items = items.Select(MapToDto).ToList(),
            Page = safePage,
            PageSize = safePageSize,
            TotalCount = totalCount
        };
    }

    public async Task<UnreadCountDto> GetMyUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var count = await _notificationRepository.GetUnreadCountAsync(userId, cancellationToken);
        return new UnreadCountDto { UnreadCount = count };
    }

    public async Task<NotificationDto> MarkAsReadAsync(int notificationId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var notification = await _notificationRepository.GetByIdAsync(notificationId, cancellationToken)
            ?? throw new NotFoundException($"Notification {notificationId} not found.");

        if (notification.UserId != userId)
        {
            throw new ForbiddenException("You cannot modify another user's notification.");
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            await _notificationRepository.SaveChangesAsync(cancellationToken);
        }

        return MapToDto(notification);
    }

    public async Task MarkAllAsReadAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        await _notificationRepository.MarkAllAsReadAsync(userId, cancellationToken);
    }

    private static NotificationDto MapToDto(Notification n) => new()
    {
        NotificationId = n.NotificationId,
        HandoverId = n.HandoverId,
        Type = n.Type,
        Title = n.Title,
        Message = n.Message,
        IsRead = n.IsRead,
        CreatedAt = n.CreatedAt
    };
}
