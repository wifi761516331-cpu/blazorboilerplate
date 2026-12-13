using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Auth;

/// <summary>
/// 浏览器 ↔ Web 宿主认证（BFF 双令牌无感刷新版）：
/// 登录接口把 2 分钟 AccessToken + 7 天 RefreshToken 一起放进【加密的 HttpOnly Cookie 认证票据】；
/// 浏览器只见 Cookie，Web 调 API 时由 BffTokenRefreshService 自动在临近过期时无感刷新并回写 Cookie。
/// </summary>
public static class WebAuth
{
    public const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string AccessClaim = "sf_access";
    public const string RefreshClaim = "sf_refresh";
    public const string ExpiresAtClaim = "sf_exp";
    public const string DisplayNameClaim = "sf_display";
    public const string LoginPath = "/login";

    public sealed record LoginRequest(string Email, string Password);

    public sealed record LoginResponse(
        string Token,
        string RefreshToken,
        long ExpiresAt,
        string Email,
        string DisplayName,
        string[] Roles,
        string[] Permissions);

    public static IServiceCollection AddWebHostAuth(this IServiceCollection services)
    {
        services.AddAuthentication(CookieScheme)
            .AddCookie(CookieScheme, options =>
            {
                options.Cookie.Name = "sf_auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.Path = "/";
                options.LoginPath = LoginPath;
                options.AccessDeniedPath = LoginPath;
                // Cookie 与 7 天 RefreshToken 对齐；内部 2 分钟 AccessToken 由 BffTokenRefreshService 无感滚动刷新
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.Events.OnRedirectToLogin = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization();
        services.AddCascadingAuthenticationState();
        services.AddHttpContextAccessor();
        services.AddSingleton<BffTokenRefreshService>();
        return services;
    }

    public static async Task<ClaimsPrincipal> SignInCookieAsync(HttpContext ctx, LoginResponse result)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, result.Email),
            new(ClaimTypes.Name, result.DisplayName),
            new(ClaimTypes.Email, result.Email),
            new(AccessClaim, result.Token),
            new(RefreshClaim, result.RefreshToken ?? ""),
            new(ExpiresAtClaim, result.ExpiresAt.ToString()),
            new(DisplayNameClaim, result.DisplayName)
        };
        claims.AddRange(result.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(result.Permissions.Select(p => new Claim("perm", p)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme));
        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            AllowRefresh = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7)
        };
        await ctx.SignInAsync(CookieScheme, principal, properties);
        ctx.User = principal;
        return principal;
    }

    /// <summary>映射登录/登出/刷新/当前用户端点（供 Blazor 登录页与 WASM 客户端调用）。</summary>
    public static IEndpointRouteBuilder MapWebAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/webauth/login", async (
            HttpContext ctx, IHttpClientFactory factory, LoginRequest request, CancellationToken ct) =>
        {
            try
            {
                var client = factory.CreateClient("bff-auth");
                var apiResp = await client.PostApiAsync<LoginResponse>("api/auth/login", request, ct);
                if (apiResp.Code == 423)
                    return Results.Json(new { error = "系统尚未安装，请先完成安装向导", needSetup = true }, statusCode: 423);
                if (!apiResp.Success || apiResp.Data is null)
                    return Results.Json(new { error = string.IsNullOrWhiteSpace(apiResp.Message) ? "邮箱或密码错误" : apiResp.Message }, statusCode: 401);

                var result = apiResp.Data;
                await SignInCookieAsync(ctx, result);
                return Results.Ok(new { displayName = result.DisplayName, email = result.Email });
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = $"无法连接认证服务：{ex.Message}" }, statusCode: 500);
            }
        }).AllowAnonymous().DisableAntiforgery();

        endpoints.MapPost("/api/webauth/refresh", async (
            HttpContext ctx, BffTokenRefreshService refresher, CancellationToken ct) =>
        {
            if (ctx.User.Identity?.IsAuthenticated != true)
                return Results.Unauthorized();

            var email = ctx.User.FindFirstValue(ClaimTypes.Email);
            var access = ctx.User.FindFirstValue(AccessClaim);
            var refresh = ctx.User.FindFirstValue(RefreshClaim);
            long.TryParse(ctx.User.FindFirstValue(ExpiresAtClaim), out var exp);

            var (newToken, refreshed) = await refresher.EnsureValidTokenAsync(
                email, access, refresh, exp > 0 ? exp : null, forceRefresh: true, ct);

            if (string.IsNullOrWhiteSpace(newToken))
            {
                await ctx.SignOutAsync(CookieScheme);
                return Results.Unauthorized();
            }

            if (refreshed is not null)
                await SignInCookieAsync(ctx, refreshed);

            return Results.Ok(new { ok = true });
        }).AllowAnonymous().DisableAntiforgery();

        endpoints.MapPost("/api/webauth/logout", async (HttpContext ctx, BffTokenRefreshService refresher) =>
        {
            refresher.ClearUser(ctx.User.FindFirstValue(ClaimTypes.Email));
            await ctx.SignOutAsync(CookieScheme);
            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery();

        endpoints.MapGet("/api/webauth/me", async (
            HttpContext ctx, BffTokenRefreshService refresher, CancellationToken ct) =>
        {
            var user = ctx.User;
            if (user.Identity?.IsAuthenticated != true)
                return Results.Json(new { authenticated = false });

            // 若内部 2 分钟 AccessToken 已临近过期，顺手无感刷新并更新 Cookie 与最新权限
            var email = user.FindFirstValue(ClaimTypes.Email);
            var access = user.FindFirstValue(AccessClaim);
            var refresh = user.FindFirstValue(RefreshClaim);
            long.TryParse(user.FindFirstValue(ExpiresAtClaim), out var exp);

            if (!string.IsNullOrWhiteSpace(refresh) && BffTokenRefreshService.NeedsRefresh(access, exp > 0 ? exp : null))
            {
                var (token, refreshed) = await refresher.EnsureValidTokenAsync(
                    email, access, refresh, exp > 0 ? exp : null, forceRefresh: false, ct);
                if (string.IsNullOrWhiteSpace(token))
                {
                    await ctx.SignOutAsync(CookieScheme);
                    return Results.Json(new { authenticated = false });
                }
                if (refreshed is not null)
                    user = await SignInCookieAsync(ctx, refreshed);
            }

            return Results.Json(new
            {
                authenticated = true,
                displayName = user.FindFirstValue(DisplayNameClaim) ?? user.FindFirstValue(ClaimTypes.Name),
                email = user.FindFirstValue(ClaimTypes.Email),
                roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray(),
                permissions = user.FindAll("perm").Select(c => c.Value).ToArray()
            });
        }).AllowAnonymous();

        return endpoints;
    }
}
