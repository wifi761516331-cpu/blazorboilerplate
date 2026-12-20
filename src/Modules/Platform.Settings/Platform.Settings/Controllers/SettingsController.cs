using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Settings.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Settings.Controllers;

/// <summary>
/// 系统设置 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。
/// 端点由 SettingsApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧走 ODataQuery + ODataQueryOptions；命令侧走 CQRS Dispatcher 管线。
/// </summary>
[RequirePermission("Platform.Settings.Read")]
public sealed class SettingsController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>设置列表（OData $filter/$orderby/$skip/$top；自动排除 UserPref:* 个人偏好键）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<SettingDto>>>> List(
        ODataQueryOptions<SettingDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<SettingDto>, PagedResult<SettingDto>>(new(odata), ct));

    /// <summary>更新单项设置。</summary>
    [HttpPut]
    [RequirePermission("Platform.Settings.Write")]
    public async Task<ActionResult<ApiResult>> Update(string key, [FromBody] UpdateSettingInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new UpdateSettingCommand(key, input.Value), ct);
        return Success();
    }

    public sealed record UpdateSettingInput(string Value);
}
