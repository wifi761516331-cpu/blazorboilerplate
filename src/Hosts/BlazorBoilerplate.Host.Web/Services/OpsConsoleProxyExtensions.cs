using System.Text;
using System.Text.RegularExpressions;
using BlazorBoilerplate.Abstractions;
using Yarp.ReverseProxy.Configuration;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// 运维面板同源反向代理（YARP）：
/// Headlamp / CAP Dashboard / Aspire Dashboard 全部经 Web 宿主按同源路径转发，
/// 浏览器只访问主站域名，服务器无需为面板单独暴露端口给外网。
///
/// 路径前缀与面板自身的 base path 严格对齐——iframe 内的 SPA 会请求绝对路径资源
/// （如 Headlamp 的 /headlamp/static/xxx、CAP 的 /cap/api/xxx），前缀一致才能命中代理：
///   /headlamp/{**path} → k3d Traefik 的 /headlamp/{**path}（保留前缀）
///   /cap/{**path}      → CAP Dashboard 的 /cap/{**path}（保留前缀）
///   /aspire/{**path}   → Aspire Dashboard 的 /{**path}（去掉 /aspire 前缀，见下）
///
/// Aspire Dashboard 官方不支持子路径（<base href="/"> 写死，issue #4159），因此对它额外做两件事：
///   1) 仅对 HTML 页面导航请求改写 &lt;base href="/"&gt; → &lt;base href="/aspire/"&gt;，
///      使其静态资源 /_framework/* 与 SignalR /_blazor/* 都带上 /aspire 前缀命中代理；
///   2) 重写 Location 重定向，把 /structuredlogs 改为 /aspire/structuredlogs。
///   WebSocket 升级请求 Accept 不含 text/html，不进入缓冲改写分支，不受影响。
///
/// 权限：三个代理路由各自绑定一个授权策略，复用平台权限语义
/// （"*" 超级权限、精确匹配、.write 覆盖 .create/.update/.delete），无权限直接 403。
/// </summary>
public static class OpsConsoleProxyExtensions
{
    public const string ClusterPolicy = "Ops.Cluster.Read";
    public const string EventBusPolicy = "Ops.EventBus.Read";
    public const string TracingPolicy = "Ops.Tracing.Read";

    private const string AspirePrefix = "/aspire";
    private static readonly Regex BaseHrefRegex = new(
        "<base\\s+href\\s*=\\s*(?:\"[^\"]*\"|'[^']*')",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IServiceCollection AddOpsConsoleProxy(
        this IServiceCollection services, IConfiguration configuration)
    {
        // 授权策略：用 RequireAssertion 复用 HasPermission，与模块页面 / [RequirePermission] 语义完全一致
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ClusterPolicy, p => p.RequireAssertion(ctx =>
                ctx.User.HasPermission("Platform.Ops.Cluster.Read")));
            options.AddPolicy(EventBusPolicy, p => p.RequireAssertion(ctx =>
                ctx.User.HasPermission("Platform.Ops.EventBus.Read")));
            options.AddPolicy(TracingPolicy, p => p.RequireAssertion(ctx =>
                ctx.User.HasPermission("Platform.Ops.Tracing.Read")));
        });

        services.AddReverseProxy()
            .LoadFromConfig(configuration.GetSection("ReverseProxy"));

        return services;
    }

    /// <summary>
    /// 代理响应后处理：移除 iframe 阻断头；Aspire 的 base href 与重定向改写。
    /// 必须放在 UseRouting 之后、MapReverseProxy 之前生效（作为端点执行前的包裹中间件）。
    /// </summary>
    public static IApplicationBuilder UseOpsConsoleProxy(this IApplicationBuilder app)
    {
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? string.Empty;
            var isCluster = path.StartsWith("/headlamp/", StringComparison.OrdinalIgnoreCase);
            var isEventBus = path.StartsWith("/cap/", StringComparison.OrdinalIgnoreCase);
            var isAspire = path.StartsWith(AspirePrefix + "/", StringComparison.OrdinalIgnoreCase);

            if (!isCluster && !isEventBus && !isAspire)
            {
                await next();
                return;
            }

            // 只有 Aspire 的 HTML 页面导航需要缓冲改写；WebSocket / 静态资源 / API 直接透传
            var wantsHtml = ctx.Request.Headers.Accept.ToString()
                .Contains("text/html", StringComparison.OrdinalIgnoreCase);
            var rewriteAspireHtml = isAspire && wantsHtml;

            // 响应头处理：iframe 允许嵌入 + Aspire 根路径重定向改写
            ctx.Response.OnStarting(() =>
            {
                ctx.Response.Headers.Remove("X-Frame-Options");

                // HTML 缓冲改写按 UTF-8 解码，必须确保上游未压缩响应（配合下方移除 Accept-Encoding）
                if (rewriteAspireHtml)
                    ctx.Response.Headers.Remove("Content-Encoding");

                if (ctx.Response.Headers.TryGetValue("Content-Security-Policy", out var csp) && csp.Count > 0)
                {
                    var kept = csp.Where(v => !string.IsNullOrEmpty(v) &&
                                              !v.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase))
                                  .ToArray();
                    if (kept.Length == 0)
                        ctx.Response.Headers.Remove("Content-Security-Policy");
                    else
                        ctx.Response.Headers["Content-Security-Policy"] = kept;
                }

                // Aspire 访问 /aspire/ 可能 302 到 /structuredlogs（或上游绝对 URL），
                // 统一改为同源 /aspire/...，避免跳出代理（外网无法访问上游域名/端口）
                if (isAspire && ctx.Response.StatusCode is >= 300 and <= 399 &&
                    ctx.Response.Headers.TryGetValue("Location", out var location) &&
                    location.Count > 0)
                {
                    var target = location[0] ?? string.Empty;
                    string? pathPart = null;
                    if (target.StartsWith('/'))
                        pathPart = target;
                    else if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
                        pathPart = uri.PathAndQuery;

                    if (!string.IsNullOrEmpty(pathPart) &&
                        !pathPart.StartsWith(AspirePrefix + "/", StringComparison.OrdinalIgnoreCase) &&
                        !pathPart.Equals(AspirePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Response.Headers["Location"] = AspirePrefix + pathPart;
                    }
                }

                return Task.CompletedTask;
            });

            if (!rewriteAspireHtml)
            {
                await next();
                return;
            }

            // 禁止上游返回 gzip/br 压缩 HTML：否则 UTF-8 解码会得到乱码，
            // 且改写后重设的 ContentLength 与 Content-Encoding 不匹配，浏览器解压失败
            ctx.Request.Headers.Remove("Accept-Encoding");

            var originalBody = ctx.Response.Body;
            try
            {
                using var buffer = new MemoryStream();
                ctx.Response.Body = buffer;
                await next();
                ctx.Response.Body = originalBody;

                var contentType = ctx.Response.ContentType ?? string.Empty;
                if (!contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase) || buffer.Length == 0)
                {
                    buffer.Position = 0;
                    await buffer.CopyToAsync(originalBody);
                    return;
                }

                var html = Encoding.UTF8.GetString(buffer.ToArray());
                var baseTag = $"<base href=\"{AspirePrefix}/\">";
                if (BaseHrefRegex.IsMatch(html))
                    html = BaseHrefRegex.Replace(html, baseTag, 1);
                else if (html.Contains("<head", StringComparison.OrdinalIgnoreCase))
                    html = new Regex("(<head[^>]*>)", RegexOptions.IgnoreCase).Replace(html, $"$1{baseTag}", 1);
                var bytes = Encoding.UTF8.GetBytes(html);
                ctx.Response.ContentLength = bytes.Length;
                await originalBody.WriteAsync(bytes);
            }
            finally
            {
                ctx.Response.Body = originalBody;
            }
        });

        return app;
    }
}
