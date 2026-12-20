using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using BlazorBoilerplate.Host.Web.Auth;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// 同源 BFF API 反向代理（含 2 分钟 AccessToken 单飞无感刷新）：
/// 1) 转发 /api/{**path} 前自动检查 Cookie 中的 AccessToken 是否临近过期（&lt;30s），
///    若临近过期则自动调用 Host.Api 刷新双令牌并静默 SignInAsync 回写 HttpOnly Cookie；
/// 2) 若上游仍返回 401 且可重试（GET/HEAD/DELETE/OPTIONS），强制刷新后透明重试一次；
/// 3) 若 RefreshToken 也过期/账号被禁用，自动 SignOutAsync 清除 Cookie 并返回 401。
/// </summary>
public static class BffApiProxyEndpoints
{
    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailers", "Transfer-Encoding", "Upgrade", "Host", "Cookie", "Authorization"
    };

    public static IEndpointRouteBuilder MapBffApiProxy(
        this IEndpointRouteBuilder endpoints,
        string apiBaseUrl,
        IReadOnlyDictionary<string, string>? moduleRoutes = null)
    {
        var upstreamBase = apiBaseUrl.TrimEnd('/');
        var routeMap = moduleRoutes is { Count: > 0 }
            ? new Dictionary<string, string>(
                moduleRoutes.Select(kv => new KeyValuePair<string, string>(kv.Key.Trim('/'), kv.Value.TrimEnd('/'))),
                StringComparer.OrdinalIgnoreCase)
            : null;

        endpoints.Map("/api/{**path}", async (
            HttpContext ctx,
            IHttpClientFactory factory,
            BffTokenRefreshService refresher,
            string path,
            CancellationToken ct) =>
        {
            var client = factory.CreateClient("bff-proxy");
            var resolvedBase = upstreamBase;
            if (routeMap is not null && !string.IsNullOrEmpty(path))
            {
                var firstSegment = path.Split('/', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrEmpty(firstSegment) && routeMap.TryGetValue(firstSegment, out var dedicatedBase))
                    resolvedBase = dedicatedBase;
            }
            var targetUrl = $"{resolvedBase}/api/{path}{ctx.Request.QueryString}";

            string? token = null;
            string? email = null;
            string? refresh = null;
            long? exp = null;

            if (ctx.User.Identity?.IsAuthenticated == true)
            {
                email = ctx.User.FindFirstValue(ClaimTypes.Email);
                token = ctx.User.FindFirstValue(WebAuth.AccessClaim);
                refresh = ctx.User.FindFirstValue(WebAuth.RefreshClaim);
                if (long.TryParse(ctx.User.FindFirstValue(WebAuth.ExpiresAtClaim), out var parsed) && parsed > 0)
                    exp = parsed;

                // 临近过期（<30s）时先单飞无感刷新，并通过 Set-Cookie 静默写回浏览器
                if (!string.IsNullOrWhiteSpace(refresh) && BffTokenRefreshService.NeedsRefresh(token, exp))
                {
                    var (freshToken, refreshed) = await refresher.EnsureValidTokenAsync(
                        email, token, refresh, exp, forceRefresh: false, ct);
                    if (string.IsNullOrWhiteSpace(freshToken))
                    {
                        await ctx.SignOutAsync(WebAuth.CookieScheme);
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await ctx.Response.WriteAsJsonAsync(new { error = "登录已过期，请重新登录" }, ct);
                        return;
                    }
                    token = freshToken;
                    if (refreshed is not null)
                        await WebAuth.SignInCookieAsync(ctx, refreshed);
                }
            }

            var hasBody = !HttpMethods.IsGet(ctx.Request.Method) &&
                          !HttpMethods.IsHead(ctx.Request.Method) &&
                          !HttpMethods.IsDelete(ctx.Request.Method) &&
                          !HttpMethods.IsTrace(ctx.Request.Method);

            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await SendUpstreamAsync(client, ctx, targetUrl, token, hasBody, ct);

                // 边界时钟偏差或旧 Cookie 导致 401 时：有 refresh 则强制刷新重试一次，无 refresh 或刷新失败则立即清 Cookie 破除死循环
                if (upstreamResp.StatusCode == HttpStatusCode.Unauthorized &&
                    ctx.User.Identity?.IsAuthenticated == true)
                {
                    if (!hasBody && !string.IsNullOrWhiteSpace(refresh))
                    {
                        var (retryToken, refreshed) = await refresher.EnsureValidTokenAsync(
                            email, token, refresh, exp, forceRefresh: true, ct);
                        if (!string.IsNullOrWhiteSpace(retryToken))
                        {
                            if (refreshed is not null)
                                await WebAuth.SignInCookieAsync(ctx, refreshed);
                            upstreamResp.Dispose();
                            upstreamResp = await SendUpstreamAsync(client, ctx, targetUrl, retryToken, hasBody: false, ct);
                        }
                        else
                        {
                            await ctx.SignOutAsync(WebAuth.CookieScheme);
                        }
                    }
                    else if (string.IsNullOrWhiteSpace(refresh))
                    {
                        await ctx.SignOutAsync(WebAuth.CookieScheme);
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                ctx.Response.StatusCode = StatusCodes.Status502BadGateway;
                await ctx.Response.WriteAsJsonAsync(new { error = $"无法连接后端 API 服务：{ex.Message}" }, ct);
                return;
            }

            using (upstreamResp)
            {
                ctx.Response.StatusCode = (int)upstreamResp.StatusCode;

                foreach (var header in upstreamResp.Headers)
                {
                    if (!HopByHopHeaders.Contains(header.Key) &&
                        !header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                        ctx.Response.Headers[header.Key] = header.Value.ToArray();
                }
                foreach (var header in upstreamResp.Content.Headers)
                {
                    if (!HopByHopHeaders.Contains(header.Key))
                        ctx.Response.Headers[header.Key] = header.Value.ToArray();
                }

                if (ctx.Response.StatusCode != StatusCodes.Status204NoContent &&
                    ctx.Response.StatusCode != StatusCodes.Status304NotModified)
                {
                    await upstreamResp.Content.CopyToAsync(ctx.Response.Body, ct);
                }
            }
        }).AllowAnonymous().DisableAntiforgery();

        return endpoints;
    }

    private static async Task<HttpResponseMessage> SendUpstreamAsync(
        HttpClient client, HttpContext ctx, string targetUrl, string? token, bool hasBody, CancellationToken ct)
    {
        using var upstreamReq = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), targetUrl);

        if (hasBody)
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

        if (!string.IsNullOrWhiteSpace(token))
            upstreamReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(upstreamReq, HttpCompletionOption.ResponseHeadersRead, ct);
    }
}
