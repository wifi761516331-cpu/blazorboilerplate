using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Platform.Auditing.Domain;

namespace Platform.Auditing.Infrastructure;

/// <summary>
/// 审计请求中间件（模块经 IModuleStartup 注册到宿主全局管道）：
/// 对所有 API 的写操作（POST/PUT/DELETE/PATCH）在响应完成后自动落一条审计事件，
/// 并采集结构化详情（状态码、耗时、UA、查询串、JSON 请求体[敏感键脱敏]），
/// 其它模块不再需要经 HTTP 上报（AuditLogsController.Create 仅保留给外部系统）。
/// <para>自审计豁免：跳过 /api/audit 自身，避免「记录审计」本身再触发审计的递归。</para>
/// </summary>
public sealed partial class AuditRequestMiddleware(RequestDelegate next, Func<AuditDbContext> dbFactory)
{
    private static readonly string[] AuditedMethods = ["POST", "PUT", "DELETE", "PATCH"];

    /// <summary>请求体最大采集字节数（超出截断）。</summary>
    private const int MaxBodyBytes = 8 * 1024;

    /// <summary>请求体 JSON 键脱敏（密码/令牌/密钥类）。</summary>
    [GeneratedRegex(
        """("(?:\w*(?:password|passwd|pwd|secret|token|credential|apikey|authorization)\w*)")\s*:\s*("[^"]*"|[^,}\]]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SensitiveKeyRegex();

    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method.ToUpperInvariant();
        var path = context.Request.Path.Value ?? "";

        var shouldAudit = AuditedMethods.Contains(method)
            && path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/audit", StringComparison.OrdinalIgnoreCase);

        if (!shouldAudit)
        {
            await next(context);
            return;
        }

        // 启用请求体缓冲并先读（next 之前请求体可读；读完重置位置供下游照常消费）。
        // 响应完成后请求体已不可读，因此必须在此刻捕获（仅 JSON，且限 8KB）。
        var isJsonBody = (context.Request.ContentType ?? "").Contains("json", StringComparison.OrdinalIgnoreCase);
        string? requestBody = null;
        if (isJsonBody)
        {
            context.Request.EnableBuffering();
            requestBody = await ReadRequestBodyAsync(context);
        }

        // 响应完成后异步落库，不阻塞请求返回
        context.Response.OnCompleted(async () =>
        {
            try
            {
                var actor = context.User?.Identity?.IsAuthenticated == true
                    ? context.User.Identity.Name ?? "unknown"
                    : "anonymous";
                var elapsedMs = context.Items.TryGetValue("SfAuditStart", out var start)
                    ? (DateTime.UtcNow.Ticks - (long)start!) / TimeSpan.TicksPerMillisecond
                    : 0;

                var entry = AuditLog.Create(
                    action: $"HTTP {method}",
                    entity: path,
                    actor: actor,
                    detail: $"响应 {(int)context.Response.StatusCode}（耗时 {elapsedMs} ms）",
                    entityId: null,
                    ip: NormalizeIp(context.Connection.RemoteIpAddress));
                entry.WithHttpDetails(
                    method: method,
                    statusCode: context.Response.StatusCode,
                    elapsedMs: elapsedMs,
                    userAgent: context.Request.Headers.UserAgent.ToString(),
                    queryString: context.Request.QueryString.Value?.TrimStart('?'),
                    requestBody: requestBody);

                await using var db = dbFactory();
                db.AuditLogs.Add(entry);
                await db.SaveChangesAsync();
            }
            catch
            {
                // 审计落库失败不应影响主流程（append-only 观测数据）
            }
        });

        context.Items["SfAuditStart"] = DateTime.UtcNow.Ticks;
        await next(context);
    }

    /// <summary>读取缓冲后的请求体（限长）并重置位置，敏感 JSON 键脱敏后返回；失败返回 null。</summary>
    private static async Task<string?> ReadRequestBodyAsync(HttpContext context)
    {
        try
        {
            var body = context.Request.Body;
            if (!body.CanSeek)
                return null;
            body.Position = 0;
            string text;
            using (var reader = new StreamReader(
                body, encoding: System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024, leaveOpen: true))
            {
                var buffer = new char[MaxBodyBytes];
                var read = await reader.ReadBlockAsync(buffer);
                if (read == 0)
                    return null;
                text = new string(buffer, 0, read);
            }
            body.Position = 0; // 复位，供下游管线照常读取
            return SensitiveKeyRegex().Replace(text, "$1: \"***\"") + (text.Length >= MaxBodyBytes ? "…" : "");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>规范化客户端 IP：IPv4 映射 IPv6（::ffff:x.x.x.x）统一显示为纯 IPv4。</summary>
    private static string? NormalizeIp(IPAddress? address) =>
        address is null ? null : address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
}
