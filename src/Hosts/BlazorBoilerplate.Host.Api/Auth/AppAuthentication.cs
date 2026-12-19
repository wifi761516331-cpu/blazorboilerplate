using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Api.Auth;

public static class AppAuthSchemes
{
    public const string Bearer = "AppBearer";
}

/// <summary>
/// 校验自签 JWT 的 Bearer 认证处理器。无 Authorization 头时匿名放行：
/// 平台自身端点（setup/health）与未标注权限的控制器保持原有访问规则，需登录的控制器各自标 [RequirePermission]。
/// </summary>
public sealed class AppBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    JwtTokenService tokens)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // 常规：Authorization: Bearer {token}
        var header = Request.Headers.Authorization.ToString();
        string? rawToken = null;
        if (!string.IsNullOrWhiteSpace(header) && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            rawToken = header[7..].Trim();

        // SignalR 握手是浏览器 GET，无法设置自定义 Header——仅对 /hubs 路径放行 query: ?access_token={token}，
        // 避免普通 REST API 将敏感 Token 泄露到反向代理访问日志与 Referer 中。
        if (string.IsNullOrWhiteSpace(rawToken) && Request.Path.StartsWithSegments("/hubs"))
        {
            var queryToken = Request.Query["access_token"].ToString();
            if (!string.IsNullOrWhiteSpace(queryToken))
                rawToken = queryToken.Trim();
        }

        if (string.IsNullOrWhiteSpace(rawToken))
            return Task.FromResult(AuthenticateResult.NoResult());

        using var payload = tokens.Validate(rawToken);
        if (payload is null)
            return Task.FromResult(AuthenticateResult.Fail("Invalid or expired access token."));

        var root = payload.RootElement;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, JwtTokenService.ReadString(root, "sub") ?? string.Empty),
            new(ClaimTypes.Name, JwtTokenService.ReadString(root, "name") ?? string.Empty),
            new(ClaimTypes.Email, JwtTokenService.ReadString(root, "email") ?? string.Empty)
        };
        claims.AddRange(JwtTokenService.ReadArray(root, "roles").Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(JwtTokenService.ReadArray(root, "perms").Select(p => new Claim("perm", p)));

        var identity = new ClaimsIdentity(claims, AppAuthSchemes.Bearer);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), AppAuthSchemes.Bearer);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

/// <summary>当前用户 claims 便捷读取与权限判定。</summary>
public static class AppUserExtensions
{
    public static bool HasPermission(this ClaimsPrincipal user, string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return true;
        var perms = user.FindAll("perm").Select(c => c.Value).ToList();
        if (perms.Any(p => p == "*" || string.Equals(p, code, StringComparison.OrdinalIgnoreCase))) return true;

        // 兼容 .write 权限码与细粒度 .create/.update/.delete
        if (code.EndsWith(".create", StringComparison.OrdinalIgnoreCase) ||
            code.EndsWith(".update", StringComparison.OrdinalIgnoreCase) ||
            code.EndsWith(".delete", StringComparison.OrdinalIgnoreCase))
        {
            var lastDot = code.LastIndexOf('.');
            var writeCode = string.Concat(code.AsSpan(0, lastDot), ".write");
            return perms.Any(p => string.Equals(p, writeCode, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }
}

/// <summary>API 宿主认证注册扩展。</summary>
public static class AppAuthPipelineExtensions
{
    /// <param name="contentRootPath">宿主内容根目录。</param>
    /// <param name="dataDirectory">平台数据目录：JWT 签名密钥落盘位置，需与数据库同卷持久化。</param>
    public static IServiceCollection AddAppAuthentication(this IServiceCollection services, string contentRootPath, string? dataDirectory = null)
    {
        services.AddSingleton(new JwtTokenService(contentRootPath, keyDirectory: dataDirectory));
        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = AppAuthSchemes.Bearer;
                options.DefaultChallengeScheme = AppAuthSchemes.Bearer;
            })
            .AddScheme<AuthenticationSchemeOptions, AppBearerHandler>(AppAuthSchemes.Bearer, null);
        services.AddAuthorization();
        return services;
    }
}
