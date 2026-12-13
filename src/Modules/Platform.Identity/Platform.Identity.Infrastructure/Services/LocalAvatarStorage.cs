using Platform.Identity.Application;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Infrastructure;

/// <summary>基于本地数据目录（data/avatars）的用户头像文件存储实现。</summary>
public sealed class LocalAvatarStorage(SetupService setupService) : IAvatarStorage
{
    private static readonly Dictionary<string, string> AllowedAvatarExts = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml"
    };

    public async Task<(string fileName, string avatarUrl)> SaveAsync(Guid userId, string ext, Stream content, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ext) || !AllowedAvatarExts.ContainsKey(ext))
            throw new DomainRuleException("仅支持 PNG / JPG / WEBP / SVG 图片格式");

        var avatarDir = Path.Combine(setupService.DataDirectory, "avatars");
        Directory.CreateDirectory(avatarDir);

        foreach (var old in Directory.EnumerateFiles(avatarDir, $"{userId:N}.*"))
        {
            try { File.Delete(old); } catch { }
        }

        var fileName = $"{userId:N}{ext.ToLowerInvariant()}";
        var fullPath = Path.Combine(avatarDir, fileName);
        await using (var fs = File.Create(fullPath))
            await content.CopyToAsync(fs, ct);

        var avatarUrl = $"/api/account/avatar/{fileName}?v={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        return (fileName, avatarUrl);
    }

    public (Stream stream, string contentType)? OpenRead(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains("..") || fileName.Contains('/') || fileName.Contains('\\'))
            return null;

        var ext = Path.GetExtension(fileName);
        if (!AllowedAvatarExts.TryGetValue(ext, out var contentType))
            return null;

        var fullPath = Path.Combine(setupService.DataDirectory, "avatars", fileName);
        if (!File.Exists(fullPath))
            return null;

        return (File.OpenRead(fullPath), contentType);
    }
}
