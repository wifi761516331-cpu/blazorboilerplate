using BlazorBoilerplate.Abstractions.FileStorage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace BlazorBoilerplate.Host.Api.Controllers;

/// <summary>
/// 平台统一文件读取兜底端点：/api/file/{scene}/{**key}。
/// 已安装文件模块时，Files 模块经覆盖级路由（FileSceneAccessRouteProvider）截获本路径，
/// 读取先经元数据过滤（删除记录即不可见）；本端点仅在模块未加载时兜底，直接按字节读取。
/// scene 后的所有路径段共同组成存储键，可含任意层级子目录
/// （如 /api/file/avatar/2026/12/avatar_local_xxx.svg）。
/// provider 从 key 的文件名段解析，经 IFileStore 路由读取；公开流式返回，no-cache 避免陈旧缓存。
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/file")]
public sealed class FileController(IFileStore store) : ControllerBase
{
    private static readonly FileExtensionContentTypeProvider MimeProvider = new();

    /// <summary>Order 压到最大：永远让位于模块覆盖级路由（其约定路由端点序号有限）；模块卸载后本端点自动生效。</summary>
    [HttpGet("{scene}/{**key}", Order = int.MaxValue)]
    public async Task<IActionResult> Get(string scene, string key, CancellationToken ct)
    {
        _ = scene; // 预留：未来按场景做权限判断。

        if (!IsSafeKey(key, out var fileName))
            return BadRequest();

        var provider = ProviderFromKey(fileName) ?? store.DefaultProvider;
        var contentType = MimeProvider.TryGetContentType(fileName, out var resolved)
            ? resolved
            : "application/octet-stream";

        var stream = await store.DownloadAsync(new FileRef(key, provider, fileName, contentType, 0), ct);
        if (stream is null)
            return NotFound();

        // 兜底端点（模块未加载）同样用 no-cache：与模块端点行为一致，避免陈旧缓存。
        Response.Headers.CacheControl = "no-cache";
        return File(stream, contentType, enableRangeProcessing: true);
    }

    /// <summary>
    /// key 允许 '/' 作为子目录分隔，但拒绝路径穿越、反斜杠、前导斜杠与空段。
    /// </summary>
    private static bool IsSafeKey(string? key, out string fileName)
    {
        fileName = string.Empty;
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..") ||
            key.StartsWith('/') || key.Contains('\\'))
            return false;

        var segments = key.Split('/');
        if (segments.Any(string.IsNullOrWhiteSpace))
            return false;

        fileName = segments[^1];
        return true;
    }

    /// <summary>文件名形如 {scene}_{provider}_{owner}{ext}，第二段即 provider。</summary>
    private static string? ProviderFromKey(string fileName)
    {
        var first = fileName.IndexOf('_');
        if (first <= 0)
            return null;

        var second = fileName.IndexOf('_', first + 1);
        if (second <= first + 1)
            return null;

        var provider = fileName[(first + 1)..second];
        return provider.Length is > 0 and <= 32 && provider.All(char.IsLetterOrDigit)
            ? provider
            : null;
    }
}
