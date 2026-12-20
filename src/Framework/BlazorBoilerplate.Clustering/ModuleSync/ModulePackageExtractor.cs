using System.IO.Compression;

namespace BlazorBoilerplate.Clustering.ModuleSync;

/// <summary>模块 .zip 包安全解压工具（带路径穿越防护与套层目录自动剥离）。</summary>
public static class ModulePackageExtractor
{
    /// <summary>
    /// 将模块 .zip 流安全解压到 <c>{modulesRoot}/{moduleId}/{version}</c>。
    /// 禁止 id/version 或压缩包条目包含路径穿越字符。
    /// </summary>
    public static void ExtractToModuleDirectory(Stream zipStream, string modulesRoot, string moduleId, string version)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(modulesRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (moduleId.Contains("..") || moduleId.Contains('/') || moduleId.Contains('\\') ||
            version.Contains("..") || version.Contains('/') || version.Contains('\\'))
            throw new InvalidOperationException($"模块标识或版本包含非法路径字符：{moduleId}@{version}");

        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modulesRoot)) + Path.DirectorySeparatorChar;
        var targetDir = Path.GetFullPath(Path.Combine(modulesRoot, moduleId, version));
        if (!targetDir.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"目标解压目录越界：{targetDir}");

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var manifestEntry = archive.Entries.FirstOrDefault(e =>
            string.Equals(e.Name, "manifest.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("模块包内缺少 manifest.json");

        var prefix = manifestEntry.FullName.Length > manifestEntry.Name.Length
            ? manifestEntry.FullName[..^manifestEntry.Name.Length]
            : "";

        Directory.CreateDirectory(targetDir);
        var targetDirWithSep = Path.TrimEndingDirectorySeparator(targetDir) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            var relative = !string.IsNullOrEmpty(prefix) && entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? entry.FullName[prefix.Length..]
                : entry.FullName;

            var destPath = Path.GetFullPath(Path.Combine(targetDir, relative));
            if (!destPath.StartsWith(targetDirWithSep, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"检测到非法压缩包路径（路径穿越）：{entry.FullName}");

            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
        }
    }
}
