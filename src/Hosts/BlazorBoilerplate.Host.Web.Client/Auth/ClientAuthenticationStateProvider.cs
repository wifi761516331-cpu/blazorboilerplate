using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace BlazorBoilerplate.Host.Web.Client.Auth;

/// <summary>
/// WASM 端认证态提供器：调用同源 BFF 端点 GET /api/webauth/me（浏览器自动携带 HttpOnly Cookie），
/// 还原包含 DisplayName / Email / Roles / perm 的 ClaimsPrincipal，使页面与按钮级权限校验双端一致。
/// 通过缓存 in-flight Task 实现并发请求合并（Singleflight），避免首屏多个组件同时触发重复 /api/webauth/me。
/// </summary>
public sealed class ClientAuthenticationStateProvider(HttpClient http) : AuthenticationStateProvider
{
    private Task<AuthenticationState>? _cachedTask;

    private sealed class MeResponse
    {
        public bool Authenticated { get; set; }
        public string? DisplayName { get; set; }
        public string? Email { get; set; }
        public string[] Roles { get; set; } = [];
        public string[] Permissions { get; set; } = [];
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync()
        => _cachedTask ??= LoadAuthenticationStateAsync();

    private async Task<AuthenticationState> LoadAuthenticationStateAsync()
    {
        try
        {
            var me = await http.GetFromJsonAsync<MeResponse>("api/webauth/me");
            if (me is { Authenticated: true })
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, me.Email ?? ""),
                    new(ClaimTypes.Name, me.DisplayName ?? me.Email ?? "管理员"),
                    new(ClaimTypes.Email, me.Email ?? ""),
                    new("sf_display", me.DisplayName ?? me.Email ?? "管理员")
                };
                claims.AddRange(me.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
                claims.AddRange(me.Permissions.Select(p => new Claim("perm", p)));

                return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "bff-cookie")));
            }
        }
        catch
        {
            // 网络异常时清空缓存任务，允许下次重试
            _cachedTask = null;
        }

        return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));
    }

    public void Invalidate()
    {
        _cachedTask = null;
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }
}
