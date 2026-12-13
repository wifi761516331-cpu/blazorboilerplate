using System.Text;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling.Jobs;

/// <summary>HTTP Webhook 回调作业（平台内置）：按配置发送 HTTP 请求并校验 2xx 状态码。</summary>
public sealed class HttpWebhookJob : ITaskJob
{
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan // 由执行器的单次运行 CancellationToken 精确控制超时
    };

    public string Name => "http-webhook";
    public string DisplayName => "HTTP Webhook 回调";
    public string Description => "向指定 HTTP(S) 端点发送 GET/POST/PUT 请求，返回 2xx 状态码视为成功。";
    public string DefaultPayload => "{\"url\":\"https://httpbin.org/post\",\"method\":\"POST\",\"body\":\"{\\\"source\\\":\\\"blazorboilerplate\\\"}\"}";

    public async Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return (false, "缺少 Webhook 参数配置（需提供 JSON 格式的 url）");

        string? url = null;
        string method = "POST";
        string? body = null;
        Dictionary<string, string>? headers = null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
                url = urlEl.GetString()?.Trim();
            if (root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String)
            {
                var m = methodEl.GetString()?.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(m))
                    method = m;
            }
            if (root.TryGetProperty("body", out var bodyEl))
            {
                body = bodyEl.ValueKind == JsonValueKind.String
                    ? bodyEl.GetString()
                    : bodyEl.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                        ? bodyEl.GetRawText()
                        : null;
            }
            if (root.TryGetProperty("headers", out var headersEl) && headersEl.ValueKind == JsonValueKind.Object)
            {
                headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in headersEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        headers[prop.Name] = prop.Value.GetString() ?? "";
                }
            }
        }
        catch (JsonException ex)
        {
            return (false, $"Webhook 参数 JSON 格式无效：{ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return (false, "Webhook URL 无效，必须为 http:// 或 https:// 开头的完整地址");
        }

        var httpMethod = method switch
        {
            "GET" => HttpMethod.Get,
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "DELETE" => HttpMethod.Delete,
            "PATCH" => HttpMethod.Patch,
            _ => HttpMethod.Post
        };

        using var request = new HttpRequestMessage(httpMethod, uri);
        if (headers is not null)
        {
            foreach (var (k, v) in headers)
                request.Headers.TryAddWithoutValidation(k, v);
        }

        if (!string.IsNullOrEmpty(body) && httpMethod != HttpMethod.Get)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await SharedClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var content = await response.Content.ReadAsStringAsync(ct);
        var snippet = string.IsNullOrWhiteSpace(content)
            ? ""
            : content.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (snippet.Length > 180)
            snippet = snippet[..180] + "…";

        var summary = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
            + (string.IsNullOrEmpty(snippet) ? "" : $"：{snippet}");
        return (response.IsSuccessStatusCode, summary);
    }
}
