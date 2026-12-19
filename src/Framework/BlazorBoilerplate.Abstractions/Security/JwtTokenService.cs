using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 自签 JWT（HS256，零外部包）——宿主校验与模块签发共用同一实现，
/// 放在共享契约程序集（Abstractions 已在模块 ALC 白名单）确保类型单一、密钥契约一致。
/// 签名密钥持久化在 data/auth.key（首次启动随机生成），重启后已签发 token 仍可校验。
/// </summary>
public sealed class JwtTokenService
{
    public const string AccessType = "access";
    public const string RefreshType = "refresh";

    private readonly byte[] _key;
    private readonly int _accessSeconds;
    private readonly int _refreshSeconds;

    public int AccessLifetimeSeconds => _accessSeconds;

    /// <param name="contentRootPath">宿主内容根目录（未显式指定 <paramref name="keyDirectory"/> 时，密钥落在 {contentRootPath}/data/auth.key）。</param>
    /// <param name="keyDirectory">签名密钥目录（一般为平台数据目录）。指定后优先于 contentRootPath 推导，
    /// 保证容器部署时密钥与数据库同卷持久化，重启后已签发 token 仍然有效。</param>
    public JwtTokenService(string contentRootPath, string? signingKey = null,
        int accessLifetimeSeconds = 120, int refreshLifetimeSeconds = 7 * 24 * 3600,
        string? keyDirectory = null)
    {
        _accessSeconds = accessLifetimeSeconds > 0 ? accessLifetimeSeconds : 120;
        _refreshSeconds = refreshLifetimeSeconds > 0 ? refreshLifetimeSeconds : 7 * 24 * 3600;

        if (!string.IsNullOrWhiteSpace(signingKey) && signingKey.Length >= 32)
        {
            _key = Encoding.UTF8.GetBytes(signingKey);
            return;
        }

        var dir = !string.IsNullOrWhiteSpace(keyDirectory)
            ? keyDirectory
            : Path.Combine(contentRootPath, "data");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "auth.key");
        if (File.Exists(path))
        {
            _key = Convert.FromBase64String(File.ReadAllText(path).Trim());
        }
        else
        {
            _key = RandomNumberGenerator.GetBytes(32);
            File.WriteAllText(path, Convert.ToBase64String(_key));
        }
    }

    /// <summary>签发 access token（claims 携带 roles/perms，供 API 授权与 Web UI 使用）。</summary>
    public string IssueAccessToken(Guid userId, string email, string displayName,
        IReadOnlyList<string> roles, IReadOnlyList<string> permissions)
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(),
            ["name"] = displayName,
            ["email"] = email,
            ["roles"] = roles,
            ["perms"] = permissions,
            ["typ"] = AccessType,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddSeconds(_accessSeconds).ToUnixTimeSeconds()
        };
        return Encode(payload);
    }

    /// <summary>签发 refresh token（仅携带 sub/email，默认 7 天有效期，用于无感换发 2 分钟 access token）。</summary>
    public string IssueRefreshToken(Guid userId, string email)
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(),
            ["email"] = email,
            ["typ"] = RefreshType,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddSeconds(_refreshSeconds).ToUnixTimeSeconds()
        };
        return Encode(payload);
    }

    /// <summary>轻量读取 JWT payload 中的 exp（Unix 秒），供 BFF 判断是否临近过期（不替代服务端验签）。</summary>
    public static long? ReadExpirationUnix(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return null;
            using var doc = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            return doc.RootElement.TryGetProperty("exp", out var exp) && exp.ValueKind == JsonValueKind.Number
                ? exp.GetInt64()
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>校验签名/有效期/类型；失败返回 null。返回解析后的 payload。</summary>
    public JsonDocument? Validate(string token, string expectedType = AccessType)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return null;
            var expected = Sign($"{parts[0]}.{parts[1]}");
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(parts[2])))
                return null;

            var payload = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            var root = payload.RootElement;
            if (!root.TryGetProperty("typ", out var typ) || typ.GetString() != expectedType)
            {
                payload.Dispose();
                return null;
            }
            if (!root.TryGetProperty("exp", out var exp) || exp.GetInt64() <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                payload.Dispose();
                return null;
            }
            return payload;
        }
        catch
        {
            return null;
        }
    }

    public static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static string[] ReadArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
            : [];

    private string Encode(Dictionary<string, object> payload)
    {
        var header = Base64UrlEncode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var body = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload));
        return $"{header}.{body}.{Sign($"{header}.{body}")}";
    }

    private string Sign(string data)
    {
        var hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(data));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}
