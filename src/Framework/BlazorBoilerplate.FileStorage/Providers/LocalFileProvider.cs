using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.FileStorage;

/// <summary>
/// 本地磁盘实现：文件落在 {DataDirectory}/{RootPath}/{key}。
/// 目录懒创建；key 可含 '/' 子目录分段，ResolveSafePath 双重校验防路径穿越。
/// </summary>
public sealed class LocalFileProvider : IFileStore
{
    public const string ProviderName = "local";

    private readonly string _rootDirectory;

    /// <param name="dataDirectory">宿主数据根目录（SetupService.DataDirectory）。</param>
    /// <param name="rootPath">存储子目录，相对 dataDirectory；绝对路径则直接使用。</param>
    public LocalFileProvider(string dataDirectory, string rootPath)
    {
        _rootDirectory = Path.IsPathRooted(rootPath)
            ? rootPath
            : Path.Combine(dataDirectory, rootPath);
    }

    public string DefaultProvider => ProviderName;

    public async Task<FileRef> UploadAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null,
        ExternalFileDescriptor? externalFile = null, CancellationToken ct = default)
    {
        var storageKey = string.IsNullOrWhiteSpace(key) ? NewKey(fileName) : key;
        var path = ResolveSafePath(storageKey);
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);

        // 原子写入：先落临时文件再重命名，避免流中断/取消留下半截损坏文件
        var tempPath = Path.Combine(dir, $".{Guid.NewGuid():N}.tmp");
        var counting = new CountingReadStream(content);
        try
        {
            await using (var target = File.Create(tempPath))
            {
                await counting.CopyToAsync(target, ct);
                await target.FlushAsync(ct);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
        return new FileRef(storageKey, ProviderName, fileName, contentType, counting.BytesRead);
    }

    public Task<Stream?> DownloadAsync(FileRef file, CancellationToken ct = default)
    {
        var path = ResolveSafePath(file.Key);
        return Task.FromResult<Stream?>(File.Exists(path) ? File.OpenRead(path) : null);
    }

    public Task DeleteAsync(FileRef file, CancellationToken ct = default)
    {
        var path = ResolveSafePath(file.Key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default) =>
        Task.FromResult(File.Exists(ResolveSafePath(file.Key)));

    public string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null) =>
        $"/api/files/blob/{Uri.EscapeDataString(file.Key)}";

    public static string NewKey(string fileName)
    {
        var rawExt = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        // 仅保留安全扩展名字符（. + 字母数字，最多 15 位），防止畸形文件名破坏路径安全
        var ext = rawExt.Length is > 1 and <= 16 && rawExt[0] == '.' && rawExt.Skip(1).All(char.IsLetterOrDigit)
            ? rawExt
            : "";
        return $"{Guid.CreateVersion7():N}{ext}";
    }

    private string ResolveSafePath(string storageKey)
    {
        // '/' 允许作为子目录分隔；其余穿越与绝对路径特征一律拒绝。
        // 冒号在 Windows 上可构成 NTFS 备用数据流，同样禁止。
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..") ||
            storageKey.StartsWith('/') || storageKey.Contains('\\') || storageKey.Contains(':'))
            throw new InvalidOperationException("非法文件存储键。");

        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_rootDirectory)) + Path.DirectorySeparatorChar;
        var relative = storageKey.Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(_rootDirectory, relative));
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("文件路径越界。");
        return full;
    }
}
