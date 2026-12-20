using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Auditing.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Controllers;

/// <summary>
/// 审计日志 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。
/// 端点由 AuditingApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧走 ODataQuery + ODataQueryOptions；命令侧走 CQRS Dispatcher 管线。
/// </summary>
[RequirePermission("Auditing.Logs.Read")]
public sealed class AuditLogsController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>审计日志分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<AuditLogDto>>>> List(
        ODataQueryOptions<AuditLogDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<AuditLogDto>, PagedResult<AuditLogDto>>(new(odata), ct));

    /// <summary>记录审计事件（保留给外部系统经 HTTP 上报；站内 API 写操作由 AuditRequestMiddleware 自动记录）。</summary>
    [HttpPost]
    [RequirePermission("Auditing.Logs.Create")]
    public async Task<ActionResult<ApiResult<RecordAuditLogResult>>> Create([FromBody] RecordInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<RecordAuditLogCommand, Guid>(new RecordAuditLogCommand(
            input.Action, input.Entity, input.Actor, input.Detail, input.EntityId, input.Ip), ct);
        return Success(new RecordAuditLogResult(id));
    }

    /// <summary>清理保留期之前的日志（如 ?days=90），返回删除条数。</summary>
    [HttpDelete]
    [RequirePermission("Auditing.Logs.Delete")]
    public async Task<ActionResult<ApiResult<ClearAuditLogsResult>>> Clear([FromQuery] int days, CancellationToken ct)
    {
        var removed = await dispatcher.SendAsync<ClearAuditLogsCommand, int>(new ClearAuditLogsCommand(days), ct);
        return Success(new ClearAuditLogsResult(removed));
    }

    public sealed record RecordInput(string Action, string Entity, string Actor, string Detail,
        string? EntityId = null, string? Ip = null);

    public sealed record RecordAuditLogResult(Guid Id);

    public sealed record ClearAuditLogsResult(int Removed);
}
