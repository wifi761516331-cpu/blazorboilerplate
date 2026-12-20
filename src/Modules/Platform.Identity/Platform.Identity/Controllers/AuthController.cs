using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Identity.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Controllers;

/// <summary>
/// 登录与无感刷新认证端点（MVC 控制器风格，经 CQRS Dispatcher 执行）：
/// - POST api/auth/login   ：校验邮箱 + PBKDF2 密码，签发 2 分钟 AccessToken + 7 天 RefreshToken；
/// - POST api/auth/refresh ：校验 RefreshToken，实时重查用户启用态与最新角色/权限，滚动签发新双令牌。
/// </summary>
public sealed class AuthController(IDispatcher dispatcher) : PlatformControllerBase
{
    public sealed record LoginInput(string Email, string Password);

    public sealed record RefreshInput(string RefreshToken);

    public sealed record LoginResult(
        string Token,
        string RefreshToken,
        long ExpiresAt,
        string Email,
        string DisplayName,
        string[] Roles,
        string[] Permissions);

    /// <summary>登录：成功返回 2 分钟 access token + 7 天 refresh token + 资料/角色/权限；失败 401。</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResult<LoginResult>>> Login([FromBody] LoginInput input, CancellationToken ct)
    {
        var outcome = await dispatcher.SendAsync<LoginCommand, AuthOutcome>(
            new LoginCommand(input.Email, input.Password), ct);

        if (!outcome.Succeeded)
            return Fail<LoginResult>(
                outcome.Error ?? "登录失败",
                outcome.IsBadRequest ? StatusCodes.Status400BadRequest : StatusCodes.Status401Unauthorized);

        var p = outcome.Payload!;
        return Success(new LoginResult(p.Token, p.RefreshToken, p.ExpiresAt, p.Email, p.DisplayName, p.Roles, p.Permissions));
    }

    /// <summary>无感刷新：校验 RefreshToken，重新读取最新用户状态与权限，滚动签发新双令牌。</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResult<LoginResult>>> Refresh([FromBody] RefreshInput input, CancellationToken ct)
    {
        var outcome = await dispatcher.SendAsync<RefreshTokenCommand, AuthOutcome>(
            new RefreshTokenCommand(input.RefreshToken), ct);

        if (!outcome.Succeeded)
            return Fail<LoginResult>(outcome.Error ?? "刷新令牌无效", StatusCodes.Status401Unauthorized);

        var p = outcome.Payload!;
        return Success(new LoginResult(p.Token, p.RefreshToken, p.ExpiresAt, p.Email, p.DisplayName, p.Roles, p.Permissions));
    }
}
