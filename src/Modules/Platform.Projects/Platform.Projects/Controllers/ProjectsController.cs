using Microsoft.AspNetCore.Mvc;
using Platform.Projects.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Projects.Controllers;

/// <summary>技能项目 API：SkillHub 榜单快照 + 技能后台下载入库。</summary>
public sealed class ProjectsController(IDispatcher dispatcher, SetupService setup) : PlatformControllerBase
{
    [RequirePermission("projects.Read")]
    public async Task<ActionResult<ApiResult<PagedSkillListDto>>> Skills(
        [FromQuery] int take = 30, [FromQuery] int page = 1, [FromQuery] bool refresh = false,
        CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<ListTopSkillsQuery, PagedSkillListDto>(
            new(take, page, refresh), ct));

    [RequirePermission("projects.Read")]
    public async Task<ActionResult<ApiResult<IReadOnlyList<string>>>> Downloaded(CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<ListDownloadedSlugsQuery, IReadOnlyList<string>>(new(), ct));

    [RequirePermission("projects.Read")]
    public async Task<ActionResult<ApiResult<IReadOnlyList<SkillItemDto>>>> Library(
        [FromQuery] int take = 50, CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<ListDownloadedSkillsQuery, IReadOnlyList<SkillItemDto>>(new(take), ct));

    /// <summary>后台下载：服务端拉取 SkillHub zip 包落盘 + 元数据入库，返回文件名。handle 为发布者消歧参数。</summary>
    [RequirePermission("projects.Download")]
    public async Task<ActionResult<ApiResult<string>>> Download(
        string slug, [FromQuery] string? handle = null, CancellationToken ct = default)
    {
        var fileName = await dispatcher.SendAsync<DownloadSkillCommand, string>(
            new DownloadSkillCommand(slug, handle), ct);
        return Success(fileName, $"技能 {slug} 已由服务端下载并保存到项目库。");
    }

    /// <summary>取技能包 zip 文件流（浏览器触发另存）。</summary>
    [RequirePermission("projects.Download")]
    public IActionResult Package(string slug)
    {
        var safeSlug = (slug ?? "").Replace("..", "").Replace('/', '_').Replace('\\', '_');
        var directory = Path.Combine(setup.DataDirectory, "projects", "skills");
        var filePath = Path.Combine(directory, $"{safeSlug}.zip");
        if (!System.IO.File.Exists(filePath))
            return NotFound(ApiResult.Fail($"技能包 {safeSlug}.zip 尚未下载，请先执行下载。", 404));
        return File(System.IO.File.OpenRead(filePath), "application/zip", $"{safeSlug}.zip");
    }
}
