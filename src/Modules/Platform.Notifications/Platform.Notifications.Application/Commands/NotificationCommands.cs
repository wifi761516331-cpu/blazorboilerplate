using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Notifications.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;
using INotificationNotifier = BlazorBoilerplate.Abstractions.Notifications.INotificationNotifier;
using RealtimeNotification = BlazorBoilerplate.Abstractions.Notifications.RealtimeNotification;
using NotificationTargets = BlazorBoilerplate.Abstractions.Notifications.NotificationTargets;
using RealtimeLevel = BlazorBoilerplate.Abstractions.Notifications.NotificationLevel;

namespace Platform.Notifications.Application;

/// <summary>发送（创建）通知命令。</summary>
public sealed record CreateNotificationCommand(
    string Title, string Content,
    NotificationLevel Level = NotificationLevel.Info, string Channel = "Web") : ICommand<Guid>;

public sealed class CreateNotificationHandler(
    INotificationDbContext db, ISettingsService settings,
    INotificationNotifier notifier, ILogger<CreateNotificationHandler> logger)
    : ICommandHandler<CreateNotificationCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateNotificationCommand command, CancellationToken ct = default)
    {
        if (!settings.GetBool("notifications.enabled", true))
            throw new DomainRuleException("管理员已在模块配置中关闭站内通知发送。");

        // 1) 账本（持久化归模块，主链路）
        var notification = Notification.Create(command.Title, command.Content, command.Level, command.Channel);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync(ct);

        // 2) 实时推送（best-effort 增强，失败不回滚账本）
        try
        {
            await notifier.NotifyAsync(
                new RealtimeNotification(
                    notification.Title,
                    notification.Content,
                    (RealtimeLevel)(int)notification.Level,
                    Category: notification.Channel,
                    ActionUrl: "/notifications",
                    OccurredAtUtc: notification.CreatedAtUtc),
                new NotificationTargets(AllUsers: true),
                ct: ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "通知 {Id} 已入账本，但实时推送失败（离线用户靠账本兜底）", notification.Id);
        }

        return notification.Id;
    }
}

/// <summary>标记单条通知已读命令（返回是否发生实际变化）。</summary>
public sealed record MarkNotificationReadCommand(Guid Id) : ICommand<bool>;

public sealed class MarkNotificationReadHandler(INotificationDbContext db)
    : ICommandHandler<MarkNotificationReadCommand, bool>
{
    public async Task<bool> HandleAsync(MarkNotificationReadCommand command, CancellationToken ct = default)
    {
        var notification = await db.Notifications.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (notification is null)
            throw new DomainRuleException("通知不存在或已被删除。");
        if (notification.IsRead) return false;
        notification.MarkRead();
        await db.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>全部标记已读命令（返回变化条数）。</summary>
public sealed record MarkAllNotificationsReadCommand : ICommand<int>;

public sealed class MarkAllNotificationsReadHandler(INotificationDbContext db)
    : ICommandHandler<MarkAllNotificationsReadCommand, int>
{
    public Task<int> HandleAsync(MarkAllNotificationsReadCommand command, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return db.Notifications
            .Where(r => !r.IsRead)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.IsRead, true)
                .SetProperty(r => r.ReadAt, now), ct);
    }
}

/// <summary>删除通知命令（返回是否存在）。</summary>
public sealed record DeleteNotificationCommand(Guid Id) : ICommand<bool>;

public sealed class DeleteNotificationHandler(INotificationDbContext db)
    : ICommandHandler<DeleteNotificationCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteNotificationCommand command, CancellationToken ct = default)
    {
        var affected = await db.Notifications.Where(r => r.Id == command.Id).ExecuteDeleteAsync(ct);
        return affected > 0;
    }
}

/// <summary>保存渠道命令（Id 为空新建，否则更新；返回渠道 Id）。</summary>
public sealed record SaveChannelCommand(Guid? Id, string Name, ChannelType Type, string Target, bool Enabled)
    : ICommand<Guid>;

public sealed class SaveChannelHandler(INotificationDbContext db) : ICommandHandler<SaveChannelCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveChannelCommand command, CancellationToken ct = default)
    {
        if (command.Id is { } id)
        {
            var existing = await db.Channels.FirstOrDefaultAsync(c => c.Id == id, ct)
                ?? throw new DomainRuleException("渠道不存在或已被删除。");
            existing.Update(command.Name, command.Target, command.Enabled);
            await db.SaveChangesAsync(ct);
            return existing.Id;
        }

        var channel = NotificationChannel.Create(command.Name, command.Type, command.Target, command.Enabled);
        db.Channels.Add(channel);
        await db.SaveChangesAsync(ct);
        return channel.Id;
    }
}

/// <summary>删除渠道命令（返回是否存在）。</summary>
public sealed record DeleteChannelCommand(Guid Id) : ICommand<bool>;

public sealed class DeleteChannelHandler(INotificationDbContext db)
    : ICommandHandler<DeleteChannelCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteChannelCommand command, CancellationToken ct = default)
    {
        var affected = await db.Channels.Where(c => c.Id == command.Id).ExecuteDeleteAsync(ct);
        return affected > 0;
    }
}
