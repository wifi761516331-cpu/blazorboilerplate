using BlazorBoilerplate.Abstractions.FileStorage;

namespace Platform.Identity.Application;

/// <summary>
/// 一类外部文件的命名约定：存储键、公开 URL、MIME 白名单、文件模块元数据 Id 与旧文件清理。
/// 每类文件（头像、后续的其他文件）各持一个实例，键中编码 provider，切换默认 provider 后旧文件仍按原 provider 读取。
/// </summary>
internal sealed class FileConventions(
    string name,
    string urlPath,
    IReadOnlyDictionary<string, string> contentTypes)
{
    /// <summary>头像文件的约定。</summary>
    internal static FileConventions Avatar { get; } = new(
        "avatar",
        "/api/file/avatar/",
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
            [".svg"] = "image/svg+xml"
        });

    internal IReadOnlyDictionary<string, string> ContentTypes => contentTypes;

    /// <summary>文件模块元数据 Id：由 owner Id 稳定派生，重复上传走 upsert 而不是新增记录。</summary>
    internal Guid FileRecordId(Guid ownerId) => new(ownerId.ToByteArray());

    internal string BuildKey(string provider, Guid ownerId, string ext) =>
        $"{name}_{provider.ToLowerInvariant()}_{ownerId:N}{Path.GetExtension(ext).ToLowerInvariant()}";

    /// <summary>按段编码，保留 '/' 作为 URL 路径分隔符（整串转义会得到 %2F，路由无法识别为分段）。</summary>
    internal string BuildUrl(FileRef saved)
    {
        var segments = saved.Key.Split('/').Select(Uri.EscapeDataString);
        return $"{urlPath}{string.Join('/', segments)}?v={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
    }

    internal FileRef AsFileRef(string key, string provider, string ext) =>
        new(key, provider, $"{name}{ext}", contentTypes[ext], 0);

    internal bool IsSafeFileName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        !fileName.Contains("..") && !fileName.Contains('/') && !fileName.Contains('\\');

    /// <summary>解析本类文件的存储键末段：{scene}_{provider}_{owner:N}{ext}；前面的子目录段忽略。</summary>
    internal bool TryParse(string key, out string provider, out Guid ownerId, out string ext)
    {
        provider = string.Empty;
        ownerId = Guid.Empty;
        ext = string.Empty;

        var fileName = key[(key.LastIndexOf('/') + 1)..];
        var prefix = $"{name}_";
        if (!IsSafeFileName(fileName) || !fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var rest = fileName[prefix.Length..];
        var split = rest.IndexOf('_');
        if (split <= 0)
            return false;

        provider = rest[..split];
        if (provider.Length is 0 or > 32 || !provider.All(char.IsLetterOrDigit))
            return false;

        var tail = rest[(split + 1)..];
        if (tail.Length < 33 || !Guid.TryParseExact(tail[..32], "N", out ownerId))
            return false;

        ext = tail[32..].ToLowerInvariant();
        return contentTypes.ContainsKey(ext);
    }

    /// <summary>从已持久化的 URL 中取出完整存储键（含子目录段）。</summary>
    internal string? KeyFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var path = url.Split('?', '#')[0];
        if (!path.StartsWith(urlPath, StringComparison.OrdinalIgnoreCase))
            return null;

        var raw = path[urlPath.Length..];
        if (raw.Length == 0)
            return null;

        try
        {
            var segments = raw.Split('/').Select(Uri.UnescapeDataString).ToArray();
            if (segments.Any(s => string.IsNullOrWhiteSpace(s) || s.Contains("..") || s.Contains('\\')))
                return null;
            return string.Join('/', segments);
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    /// <summary>数据库提交成功后清理旧文件；新旧键相同则跳过（同一存储键被覆盖）。</summary>
    internal async Task DeletePreviousAsync(
        IFileStore store, string? previousUrl, Guid ownerId, string newKey, CancellationToken ct)
    {
        var key = KeyFromUrl(previousUrl);
        if (key is null ||
            !TryParse(key, out var provider, out var parsedOwnerId, out var ext) ||
            parsedOwnerId != ownerId ||
            string.Equals(key, newKey, StringComparison.OrdinalIgnoreCase))
            return;

        await store.DeleteAsync(AsFileRef(key, provider, ext), ct);
    }
}
