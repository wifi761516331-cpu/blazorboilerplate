using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace BlazorBoilerplate.Host.Web.Auth;

/// <summary>
/// Server 端命名 HttpClient 自动附加 Bearer Token + 无感刷新处理器：
/// - 每次请求前经 BffTokenRefreshService 检查 2 分钟 AccessToken 是否临近过期（&lt;30s），自动无感换发；
/// - 若上游仍返回 401 且持有 RefreshToken，强制刷新一次并自动重试请求（Server 长连接全程无感）。
/// </summary>
public sealed class BearerHandler(
    AuthenticationStateProvider authState,
    IHttpContextAccessor accessor,
    BffTokenRefreshService refresher) : DelegatingHandler
{
    private string? _circuitAccessToken;
    private string? _circuitRefreshToken;
    private long? _circuitExpiresAt;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (email, access, refresh, exp) = await ResolveTokensAsync();

        var (validToken, refreshed) = await refresher.EnsureValidTokenAsync(
            email, access, refresh, exp, forceRefresh: false, cancellationToken);
        if (refreshed is not null)
            CacheCircuitTokens(refreshed);

        if (!string.IsNullOrWhiteSpace(validToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", validToken);

        var response = await base.SendAsync(request, cancellationToken);

        // 若因边界时钟偏差仍收到 401，且请求无不可重放流式体，则强制刷新并重试一次
        if (response.StatusCode == HttpStatusCode.Unauthorized &&
            !string.IsNullOrWhiteSpace(refresh) &&
            request.Content is null)
        {
            var (retryToken, retryRefreshed) = await refresher.EnsureValidTokenAsync(
                email, validToken, refresh, exp, forceRefresh: true, cancellationToken);
            if (!string.IsNullOrWhiteSpace(retryToken))
            {
                if (retryRefreshed is not null)
                    CacheCircuitTokens(retryRefreshed);
                response.Dispose();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", retryToken);
                response = await base.SendAsync(request, cancellationToken);
            }
        }

        return response;
    }

    private void CacheCircuitTokens(WebAuth.LoginResponse refreshed)
    {
        _circuitAccessToken = refreshed.Token;
        _circuitRefreshToken = refreshed.RefreshToken;
        _circuitExpiresAt = refreshed.ExpiresAt;
    }

    private async Task<(string? Email, string? Access, string? Refresh, long? Exp)> ResolveTokensAsync()
    {
        ClaimsPrincipal? user = accessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            try
            {
                user = (await authState.GetAuthenticationStateAsync()).User;
            }
            catch { /* 无电路时忽略 */ }
        }

        var email = user?.FindFirst(ClaimTypes.Email)?.Value;
        var access = _circuitAccessToken ?? user?.FindFirst(WebAuth.AccessClaim)?.Value;
        var refresh = _circuitRefreshToken ?? user?.FindFirst(WebAuth.RefreshClaim)?.Value;
        long? exp = _circuitExpiresAt;
        if (exp is null && long.TryParse(user?.FindFirst(WebAuth.ExpiresAtClaim)?.Value, out var parsed) && parsed > 0)
            exp = parsed;

        return (email, access, refresh, exp);
    }
}
