using Mapster;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.EntityFrameworkCore;
using Platform.Notifications.Application;
using Platform.Notifications.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Notifications.Controllers;

/// <summary>
/// 通知渠道配置 API（邮件 / 短信 / Webhook 投递目标）。
/// 端点由 NotificationsApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）。
/// </summary>
[RequirePermission("Notifications.Read")]
public sealed class ChannelsController(INotificationDbContext db, IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>渠道分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<ChannelDto>>>> List(
        ODataQueryOptions<ChannelDto> odata,
        CancellationToken ct = default)
    {
        var paged = await db.Channels.AsNoTracking()
            .OrderByDescending(c => c.CreatedAtUtc)
            .ProjectToType<ChannelDto>()
            .ToODataPagedResultAsync(odata, ct: ct);
        return SuccessPage(paged);
    }

    /// <summary>新建或更新渠道（Id 为空新建）。</summary>
    [HttpPost]
    [RequirePermission("Notifications.Manage")]
    public async Task<ActionResult<ApiResult<SaveChannelResult>>> Save([FromBody] SaveInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<SaveChannelCommand, Guid>(new SaveChannelCommand(
            input.Id, input.Name, (ChannelType)input.Type, input.Target, input.Enabled), ct);
        return Success(new SaveChannelResult(id));
    }

    /// <summary>删除渠道。</summary>
    [HttpDelete]
    [RequirePermission("Notifications.Manage")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        var exists = await dispatcher.SendAsync<DeleteChannelCommand, bool>(
            new DeleteChannelCommand(id), ct);
        if (!exists)
            return Fail("渠道不存在或已被删除。", StatusCodes.Status404NotFound);
        return Success();
    }

    public sealed record SaveInput(Guid? Id, string Name, int Type, string Target, bool Enabled = true);

    public sealed record SaveChannelResult(Guid Id);
}
