using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Tasks.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Controllers;

/// <summary>
/// 任务执行历史 API（append-only，纯薄 HTTP 适配器，OData 分页查询）。
/// 端点由 TasksApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）。
/// </summary>
[RequirePermission("Tasks.Read")]
public sealed class TaskRunsController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>执行历史分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<TaskRunDto>>>> List(
        ODataQueryOptions<TaskRunDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<TaskRunDto>, PagedResult<TaskRunDto>>(new(odata), ct));
}
