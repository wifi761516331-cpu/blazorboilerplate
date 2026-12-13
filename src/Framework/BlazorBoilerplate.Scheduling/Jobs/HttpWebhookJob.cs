using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling.Jobs;

/// <summary>HTTP Webhook 回调作业（平台内置）：按配置发送 HTTP 请求并校验 2xx 状态码（内置 SSRF 防护与响应体大小上限）。</summary>
public sealed class HttpWebhookJob : ITaskJob
{
    private const int MaxResponseBytes = 4096;

    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        AllowAutoRedirect = false // 禁止自动跟随重定向，防止通过 302 绕过 SSRF 内网校验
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

        var ssrfError = await ValidateNotPrivateAddressAsync(uri, ct);
        if (ssrfError is not null)
            return (false, ssrfError);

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
        var content = await ReadBoundedResponseAsync(response.Content, MaxResponseBytes, ct);
        var snippet = string.IsNullOrWhiteSpace(content)
            ? ""
            : content.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (snippet.Length > 180)
            snippet = snippet[..180] + "…";

        var summary = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
            + (string.IsNullOrEmpty(snippet) ? "" : $"：{snippet}");
        return (response.IsSuccessStatusCode, summary);
    }

    private static async Task<string> ReadBoundedResponseAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        var buffer = new byte[maxBytes];
        var total = 0;
        while (total < maxBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, maxBytes - total), ct);
            if (read == 0)
                break;
            total += read;
        }
        return total == 0 ? "" : Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static async Task<string?> ValidateNotPrivateAddressAsync(Uri uri, CancellationToken ct)
    {
        var host = uri.DnsSafeHost;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return "出于安全限制，Webhook 禁止访问本机地址（localhost）";

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(host, ct);
            }
            catch (SocketException ex)
            {
                return $"Webhook 域名解析失败：{ex.Message}";
            }
        }

        if (addresses.Length == 0)
            return "Webhook 域名未解析到有效 IP 地址";

        foreach (var addr in addresses)
        {
            if (IsPrivateOrReserved(addr))
                return $"出于安全限制，Webhook 禁止访问内网或保留地址（{addr}）";
        }
        return null;
    }

    private static bool IsPrivateOrReserved(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return true;

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
        {
            return bytes[0] switch
            {
                0 => true,                                            // 0.0.0.0/8
                10 => true,                                           // 10.0.0.0/8
                100 => bytes[1] is >= 64 and <= 127,                  // 100.64.0.0/10 (CGNAT)
                127 => true,                                          // 127.0.0.0/8
                169 => bytes[1] == 254,                               // 169.254.0.0/16 (Link-Local / 云元数据)
                172 => bytes[1] is >= 16 and <= 31,                   // 172.16.0.0/12
                192 => bytes[1] == 168,                               // 192.168.0.0/16
                >= 224 => true,                                       // Multicast / Reserved
                _ => false
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6 && bytes.Length == 16)
        {
            // Link-local fe80::/10, ULA fc00::/7, Multicast ff00::/8
            if ((bytes[0] & 0xfe) == 0xfc) return true;
            if (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80) return true;
            if (bytes[0] == 0xff) return true;
        }

        return false;
    }
}
