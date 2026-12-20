using Microsoft.AspNetCore.Mvc;
using Platform.Apps.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Apps.Controllers;

/// <summary>应用中心 API：按登录用户权限返回可操作模块卡片。</summary>
[RequirePermission("apps.Read")]
public sealed class AppsController(IDispatcher dispatcher) : PlatformControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResult<IReadOnlyList<OperableAppDto>>>> Operable(CancellationToken ct = default)
    {
        var permissions = User.FindAll("perm").Select(c => c.Value).ToArray();
        var isAdmin = User.IsInRole("Administrators") || permissions.Contains("*");
        return Success(await dispatcher.QueryAsync<ListOperableAppsQuery, IReadOnlyList<OperableAppDto>>(
            new(permissions, isAdmin), ct));
    }
}
