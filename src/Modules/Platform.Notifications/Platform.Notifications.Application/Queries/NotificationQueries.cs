using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Notifications.Application;

/// <summary>站内通知 OData 分页查询处理器。</summary>
public sealed class QueryNotificationsHandler(INotificationDbContext db)
    : IQueryHandler<ODataQuery<NotificationDto>, PagedResult<NotificationDto>>
{
    public Task<PagedResult<NotificationDto>> HandleAsync(ODataQuery<NotificationDto> query, CancellationToken ct = default) =>
        db.Notifications.AsNoTracking()
            .OrderByDescending(n => n.CreatedAtUtc)
            .ProjectToType<NotificationDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>通知渠道 OData 分页查询处理器。</summary>
public sealed class QueryChannelsHandler(INotificationDbContext db)
    : IQueryHandler<ODataQuery<ChannelDto>, PagedResult<ChannelDto>>
{
    public Task<PagedResult<ChannelDto>> HandleAsync(ODataQuery<ChannelDto> query, CancellationToken ct = default) =>
        db.Channels.AsNoTracking()
            .OrderByDescending(c => c.CreatedAtUtc)
            .ProjectToType<ChannelDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>查询未读通知数量。</summary>
public sealed record GetUnreadNotificationCountQuery : IQuery<int>;

public sealed class GetUnreadNotificationCountHandler(INotificationDbContext db)
    : IQueryHandler<GetUnreadNotificationCountQuery, int>
{
    public Task<int> HandleAsync(GetUnreadNotificationCountQuery query, CancellationToken ct = default)
        => db.Notifications.CountAsync(n => !n.IsRead, ct);
}
