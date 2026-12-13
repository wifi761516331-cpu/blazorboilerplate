using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.FileStorage;

/// <summary>
/// 本地磁盘实现：文件落在 {DataDirectory}/{RootPath}/{key}。
/// 目录懒创建；key 由上层归一（小写 guid+扩展名），ResolveSafePath 双重校验防路径穿越。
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

    public async Task<FileRef> SaveAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null, CancellationToken ct = default)
    {
        var storageKey = string.IsNullOrWhiteSpace(key) ? NewKey(fileName) : key;
        var path = ResolveSafePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 实际写入字节计数：不可 seek 流的 Length 不可用，必须以 CopyTo 真实读取量为准，
        // 否则上层拿 SizeBytes=0 会误判空文件而拒绝（或写入错误的元数据）。
        var counting = new CountingReadStream(content);
        await using var target = File.Create(path);
        await counting.CopyToAsync(target, ct);
        return new FileRef(storageKey, ProviderName, fileName, contentType, counting.BytesRead);
    }

    public Task<Stream?> OpenAsync(FileRef file, CancellationToken ct = default)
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
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return $"{Guid.CreateVersion7():N}{ext}";
    }

    private string ResolveSafePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..") ||
            storageKey.Contains('/') || storageKey.Contains('\\'))
            throw new InvalidOperationException("非法文件存储键。");

        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_rootDirectory)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(_rootDirectory, storageKey));
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("文件路径越界。");
        return full;
    }
}
