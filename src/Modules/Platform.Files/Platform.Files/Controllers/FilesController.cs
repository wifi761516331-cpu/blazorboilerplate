using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.Net.Http.Headers;
using Platform.Files.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Files.Controllers;

/// <summary>
/// 文件 API（纯薄 HTTP 适配器）：OData 分页元数据查询 + multipart 上传 + 流式下载 + 删除。
/// 端点由 FilesApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）。
/// </summary>
public sealed class FilesController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>文件分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    [RequirePermission("Files.Read")]
    public async Task<ActionResult<ApiResult<PagedResult<StoredFileDto>>>> List(
        ODataQueryOptions<StoredFileDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<StoredFileDto>, PagedResult<StoredFileDto>>(new(odata), ct));

    /// <summary>获取文件模块当前热配置（如单文件上传上限 MB）。</summary>
    [HttpGet]
    [RequirePermission("Files.Read")]
    public async Task<ActionResult<ApiResult<FileConfigDto>>> Config(CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<GetFileConfigQuery, FileConfigDto>(new(), ct));

    /// <summary>上传文件（multipart/form-data，字段名 file；可选 scene 如 avatar）。</summary>
    [HttpPost]
    [RequirePermission("Files.Upload")]
    [RequestSizeLimit(500 * 1024 * 1024)]
    public async Task<ActionResult<ApiResult<UploadedFileResult>>> Upload(
        IFormFile file, [FromQuery] string? scene = null, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return Fail<UploadedFileResult>("请选择要上传的文件。");

        await using var stream = file.OpenReadStream();
        var result = await dispatcher.SendAsync<UploadFileCommand, UploadedFileResult>(new UploadFileCommand(
            file.FileName, file.ContentType, stream, scene), ct);
        return Success(result);
    }

    /// <summary>下载文件（流式输出，原始文件名与 MIME 随响应）。</summary>
    [HttpGet]
    [RequirePermission("Files.Read")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var result = await dispatcher.QueryAsync<DownloadFileQuery, DownloadFileResult?>(
            new DownloadFileQuery(id), ct);
        if (result is null)
            return Fail("文件不存在或已被删除。", StatusCodes.Status404NotFound).Result!;

        return File(result.Stream, result.ContentType, result.FileName);
    }

    /// <summary>
    /// 通用字节下载端点（供 FileRef.Url 与其他模块引用）：按存储键流式输出原始文件名与 MIME。
    /// </summary>
    [HttpGet]
    [RequirePermission("Files.Read")]
    public async Task<IActionResult> Blob(string key, CancellationToken ct)
    {
        var result = await dispatcher.QueryAsync<DownloadBlobQuery, DownloadFileResult?>(
            new DownloadBlobQuery(key), ct);
        if (result is null)
            return Fail("文件不存在或已被删除。", StatusCodes.Status404NotFound).Result!;

        return File(result.Stream, result.ContentType, result.FileName);
    }

    /// <summary>
    /// 匿名公开场景白名单（如头像）；白名单之外的 scene 要求已登录，
    /// 防止未认证用户绕过 Files.Read 权限直接经本代理读取受保护文件。
    /// </summary>
    private static readonly HashSet<string> PublicScenes =
        new(StringComparer.OrdinalIgnoreCase) { "avatar" };

    /// <summary>
    /// 场景文件统一读取（/api/file/{scene}/{**key}，覆盖级路由截获宿主兜底端点）：
    /// 访问时先按本模块元数据过滤——文件管理删除记录后即使物理字节残留也不再可见。
    /// 缓存用 no-cache + ETag 条件请求：浏览器每次回源验证，未变更 304，删除立即失效。
    /// ETag 含元数据修改时间，同键覆盖上传（即便字节数相同）也能让缓存失效。
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Access(string scene, string key, CancellationToken ct)
    {
        if (!PublicScenes.Contains(scene) && User.Identity?.IsAuthenticated != true)
            return Fail("未登录或用户不存在。", StatusCodes.Status401Unauthorized).Result!;

        var result = await dispatcher.QueryAsync<DownloadBlobQuery, DownloadFileResult?>(
            new DownloadBlobQuery(key), ct);
        if (result is null)
            return Fail("文件不存在或已被删除。", StatusCodes.Status404NotFound).Result!;

        Response.Headers.CacheControl = "no-cache";
        var etag = $"\"{key}:{result.SizeBytes}:{result.ModifiedAtUtc.UtcTicks}\"";
        Response.Headers.ETag = etag;
        if (Request.Headers.IfNoneMatch.Any(t => t == etag))
        {
            await result.Stream.DisposeAsync();
            return StatusCode(StatusCodes.Status304NotModified);
        }

        // 内联展示而非触发下载：传 fileName 给 File() 会生成 attachment，浏览器访问 URL 会直接下载。
        Response.Headers.ContentDisposition =
            new ContentDispositionHeaderValue("inline") { FileNameStar = result.FileName }.ToString();
        return File(result.Stream, result.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除文件（元数据 + 物理内容）。</summary>
    [HttpDelete]
    [RequirePermission("Files.Delete")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync<DeleteFileCommand, bool>(new DeleteFileCommand(id), ct);
        return Success();
    }
}
