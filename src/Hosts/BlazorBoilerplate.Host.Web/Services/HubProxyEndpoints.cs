using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Host.Web.Auth;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// SignalR Hub 同源反向代理（BFF 范式）：
/// 浏览器只连 Web 同源的 /hubs/notifications/*，本端点从 Cookie 取 access token（临近过期先无感刷新），
/// 注入 Bearer 后转发到 Host.Api 的 Hub。前端因此不感知 API 地址、不处理 CORS、token 不出 Cookie 体系。
///
/// 传输限定 LongPolling：JS 客户端用 withTransport(HttpTransportType.LongPolling) 强制，
/// 因此这里只需转发普通 HTTP GET/POST/DELETE，不处理 WebSocket 升级帧。
/// 断线重连时重新走本代理握手，代理重新注入最新 Cookie token（复用 BFF 刷新），天然无感。
/// </summary>
public static class HubProxyEndpoints
{
    private const string HubPath = "/hubs/notifications";

    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailers", "Transfer-Encoding", "Upgrade", "Host", "Cookie", "Authorization"
    };

    public static IEndpointRouteBuilder MapHubProxy(this IEndpointRouteBuilder endpoints, string apiBaseUrl)
    {
        var upstreamBase = apiBaseUrl.TrimEnd('/');

        // 同一个 handler 映射两条路由：带子路径（negotiate/connect）与裸路径（LongPolling 的 poll GET）
        async Task HandleAsync(HttpContext ctx)
        {
            var factory = ctx.RequestServices.GetRequiredService<IHttpClientFactory>();
            var refresher = ctx.RequestServices.GetRequiredService<BffTokenRefreshService>();
            var ct = ctx.RequestAborted;
            // path 来自路由参数；裸路径 /hubs/notifications 时为 null
            var path = ctx.Request.RouteValues["path"] as string ?? string.Empty;

            // 未登录直接 401（端点 AllowAnonymous 放行中间件重定向，这里自行守门）
            if (ctx.User.Identity?.IsAuthenticated != true)
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            var token = await ResolveTokenAsync(ctx, refresher, ct);
            if (string.IsNullOrWhiteSpace(token))
            {
                await ctx.SignOutAsync(WebAuth.CookieScheme);
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            // path 为空时（/hubs/notifications?id=... 的连接 poll）不要追加尾斜杠，
            // 否则命中不到 MapHub("/hubs/notifications") 端点
            var targetUrl = string.IsNullOrEmpty(path)
                ? $"{upstreamBase}{HubPath}{ctx.Request.QueryString}"
                : $"{upstreamBase}{HubPath}/{path}{ctx.Request.QueryString}";
            var client = factory.CreateClient("bff-proxy"); // 120s 超时，覆盖 LongPolling 30s+

            using var upstreamReq = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), targetUrl);
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
            {
                upstreamReq.Content = new StreamContent(ctx.Request.Body);
                if (!string.IsNullOrWhiteSpace(ctx.Request.ContentType))
                    upstreamReq.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
            }
            foreach (var header in ctx.Request.Headers)
            {
                if (HopByHopHeaders.Contains(header.Key) ||
                    header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    continue;
                upstreamReq.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
            upstreamReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await client.SendAsync(upstreamReq, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                ctx.Response.StatusCode = StatusCodes.Status502BadGateway;
                await ctx.Response.WriteAsJsonAsync(new { error = $"无法连接实时通知服务：{ex.Message}" }, ct);
                return;
            }

            using (upstreamResp)
            {
                ctx.Response.StatusCode = (int)upstreamResp.StatusCode;
                foreach (var header in upstreamResp.Headers)
                    if (!HopByHopHeaders.Contains(header.Key) &&
                        !header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                        ctx.Response.Headers[header.Key] = header.Value.ToArray();
                foreach (var header in upstreamResp.Content.Headers)
                    if (!HopByHopHeaders.Contains(header.Key))
                        ctx.Response.Headers[header.Key] = header.Value.ToArray();

                if (ctx.Response.StatusCode != StatusCodes.Status204NoContent &&
                    ctx.Response.StatusCode != StatusCodes.Status304NotModified)
                    await upstreamResp.Content.CopyToAsync(ctx.Response.Body, ct);
            }
        }

        // 带子路径（negotiate / negotiateV1 等）与裸路径（LongPolling poll/connect）都映射到同一 handler
        endpoints.Map($"{HubPath}/{{**path}}", HandleAsync).AllowAnonymous().DisableAntiforgery();
        endpoints.Map(HubPath, HandleAsync).AllowAnonymous().DisableAntiforgery();

        return endpoints;
    }

    private static async Task<string?> ResolveTokenAsync(
        HttpContext ctx, BffTokenRefreshService refresher, CancellationToken ct)
    {
        var email = ctx.User.FindFirstValue(ClaimTypes.Email);
        var token = ctx.User.FindFirstValue(WebAuth.AccessClaim);
        var refresh = ctx.User.FindFirstValue(WebAuth.RefreshClaim);
        long.TryParse(ctx.User.FindFirstValue(WebAuth.ExpiresAtClaim), out var exp);
        long? expValue = exp > 0 ? exp : null;

        if (!string.IsNullOrWhiteSpace(refresh) && BffTokenRefreshService.NeedsRefresh(token, expValue))
        {
            var (fresh, refreshed) = await refresher.EnsureValidTokenAsync(
                email, token, refresh, expValue, forceRefresh: false, ct);
            if (!string.IsNullOrWhiteSpace(fresh))
            {
                if (refreshed is not null)
                    await WebAuth.SignInCookieAsync(ctx, refreshed);
                return fresh;
            }
        }
        return token;
    }
}
