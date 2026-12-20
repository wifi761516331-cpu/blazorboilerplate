using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Menus.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Menus.Controllers;

/// <summary>
/// 侧边栏查询 API（渲染端契约）：
/// 与 MenusController 分离是因为权限语义不同——侧边栏对全部登录用户可见，
/// 只有登录校验；具体菜单项的权限过滤由渲染端按用户权限执行（Permission 字段）。
/// </summary>
public sealed class MenusSidebarController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>按菜单系统名取启用菜单项的扁平列表（渲染端组树；includeButtons=true 时包含按钮权限节点）。</summary>
    [HttpGet]
    [RequirePermission] // 无权限码 = 仅登录校验：侧边栏对全部登录用户可见，权限过滤在渲染端执行
    public async Task<ActionResult<ApiResult<IReadOnlyList<SidebarMenuItemDto>>>> Items(
        string systemName,
        [FromQuery] bool includeButtons = false,
        CancellationToken ct = default)
    {
        var items = await dispatcher.QueryAsync<GetMenuSidebarQuery, IReadOnlyList<SidebarMenuItemDto>?>(
            new GetMenuSidebarQuery(systemName, includeButtons), ct);
        return items is null
            ? Fail<IReadOnlyList<SidebarMenuItemDto>>("菜单不存在或未发布。", StatusCodes.Status404NotFound)
            : Success(items);
    }
}
