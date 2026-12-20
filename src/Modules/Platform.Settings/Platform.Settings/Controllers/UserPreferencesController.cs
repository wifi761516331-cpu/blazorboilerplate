using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Settings.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Settings.Controllers;

/// <summary>
/// 当前登录用户的个人偏好持久化接口（纯薄 HTTP 适配器，仅注入 IDispatcher，按用户 ID 隔离）：
/// - GET    /api/settings/my/{scope}  读取当前用户在指定作用域（如 dashboard / theme）的 JSON 偏好；
/// - PUT    /api/settings/my/{scope}  保存当前用户在指定作用域的 JSON 偏好；
/// - DELETE /api/settings/my/{scope}  清除该作用域的个人偏好，回退至系统默认配置。
/// 底层复用平台设置存储（键格式：UserPref:{userId}:{scope}），全局系统设置表自动过滤该前缀。
/// </summary>
[ApiController]
[Authorize]
[Route("api/settings/my")]
public sealed class UserPreferencesController(IDispatcher dispatcher) : PlatformControllerBase
{
    public sealed record PreferencePayload(string? Value);

    [HttpGet("{scope}")]
    public async Task<ActionResult<ApiResult<object>>> Get(string scope, CancellationToken ct)
    {
        if (!TryBuildKey(scope, out var key))
            return Fail<object>("未登录或作用域无效", StatusCodes.Status401Unauthorized);

        var value = await dispatcher.QueryAsync<GetUserPreferenceQuery, string?>(
            new GetUserPreferenceQuery(key), ct);
        return Success<object>(new { scope = NormalizeScope(scope), value });
    }

    [HttpPut("{scope}")]
    public async Task<ActionResult<ApiResult>> Put(string scope, [FromBody] PreferencePayload input, CancellationToken ct)
    {
        if (!TryBuildKey(scope, out var key))
            return Fail("未登录或作用域无效", StatusCodes.Status401Unauthorized);

        await dispatcher.SendAsync(new SaveUserPreferenceCommand(key, input.Value ?? ""), ct);
        return Success();
    }

    [HttpDelete("{scope}")]
    public async Task<ActionResult<ApiResult>> Delete(string scope, CancellationToken ct)
    {
        if (!TryBuildKey(scope, out var key))
            return Fail("未登录或作用域无效", StatusCodes.Status401Unauthorized);

        await dispatcher.SendAsync(new DeleteUserPreferenceCommand(key), ct);
        return Success();
    }

    private bool TryBuildKey(string scope, out string key)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue(ClaimTypes.Email)
            ?? User.Identity?.Name;

        var cleanScope = NormalizeScope(scope);
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(cleanScope))
        {
            key = "";
            return false;
        }

        key = $"UserPref:{userId.Trim().ToLowerInvariant()}:{cleanScope}";
        return true;
    }

    private static string NormalizeScope(string scope)
    {
        var s = (scope ?? "").Trim().ToLowerInvariant();
        if (s.Length is 0 or > 40) return "";
        return s.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') ? s : "";
    }
}
