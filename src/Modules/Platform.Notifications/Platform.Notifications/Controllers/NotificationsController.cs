using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Notifications.Application;
using Platform.Notifications.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Notifications.Controllers;

/// <summary>
/// 站内通知 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。
/// 端点由 NotificationsApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧走 ODataQuery + ODataQueryOptions；命令侧走 CQRS Dispatcher 管线。
/// </summary>
[RequirePermission("Notifications.Read")]
public sealed class NotificationsController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>通知分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<NotificationDto>>>> List(
        ODataQueryOptions<NotificationDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<NotificationDto>, PagedResult<NotificationDto>>(new(odata), ct));

    /// <summary>发送（创建）通知（供其它模块 / 外部系统经 HTTP 推送）。</summary>
    [HttpPost]
    [RequirePermission("Notifications.Create")]
    public async Task<ActionResult<ApiResult<CreateNotificationResult>>> Create([FromBody] CreateInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateNotificationCommand, Guid>(new CreateNotificationCommand(
            input.Title, input.Content, (NotificationLevel)input.Level, input.Channel), ct);
        return Success(new CreateNotificationResult(id));
    }

    /// <summary>标记单条已读。</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResult<MarkReadResult>>> MarkRead(Guid id, CancellationToken ct)
    {
        var changed = await dispatcher.SendAsync<MarkNotificationReadCommand, bool>(
            new MarkNotificationReadCommand(id), ct);
        return Success(new MarkReadResult(changed));
    }

    /// <summary>全部标记已读。</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResult<MarkAllReadResult>>> MarkAllRead(CancellationToken ct)
    {
        var changed = await dispatcher.SendAsync<MarkAllNotificationsReadCommand, int>(
            new MarkAllNotificationsReadCommand(), ct);
        return Success(new MarkAllReadResult(changed));
    }

    /// <summary>删除单条通知。</summary>
    [HttpDelete]
    [RequirePermission("Notifications.Manage")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        var exists = await dispatcher.SendAsync<DeleteNotificationCommand, bool>(
            new DeleteNotificationCommand(id), ct);
        if (!exists)
            return Fail("通知不存在或已被删除。", StatusCodes.Status404NotFound);
        return Success();
    }

    public sealed record CreateInput(string Title, string Content, int Level = 0, string Channel = "Web");

    public sealed record CreateNotificationResult(Guid Id);

    public sealed record MarkReadResult(bool Changed);

    public sealed record MarkAllReadResult(int Changed);
}
