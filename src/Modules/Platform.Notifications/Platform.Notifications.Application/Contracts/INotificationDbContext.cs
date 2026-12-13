using Microsoft.EntityFrameworkCore;
using Platform.Notifications.Domain;

namespace Platform.Notifications.Application;

/// <summary>通知模块持久化抽象（依赖倒置：Application/Controllers 仅依赖此接口，不依赖 Infrastructure）。</summary>
public interface INotificationDbContext
{
    DbSet<Notification> Notifications { get; }
    DbSet<NotificationChannel> Channels { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
