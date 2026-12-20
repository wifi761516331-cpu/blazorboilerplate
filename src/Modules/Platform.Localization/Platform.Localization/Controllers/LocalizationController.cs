using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Localization.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Localization.Controllers;

/// <summary>
/// 多语言管理与运行时词典接口：
/// - 公开运行时：GET /api/localization/languages、GET /api/localization/bundle
/// - 管理后台：语言 CRUD、词条分页查询/缺失筛选/批量保存/单条重置/内置同步/JSON &amp; XML 导入导出
/// </summary>
[ApiController]
[Route("api/localization")]
public sealed class LocalizationController(IDispatcher dispatcher) : PlatformControllerBase
{
    private string CurrentActor =>
        User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "admin";

    // ---------- 公开运行时接口（前端语言切换器与词典加载） ----------

    [HttpGet("languages")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResult<LanguageSummaryDto[]>>> GetPublicLanguages(CancellationToken ct) =>
        Success(await dispatcher.QueryAsync<GetLanguagesQuery, LanguageSummaryDto[]>(
            new GetLanguagesQuery(OnlyPublished: true), ct));

    [HttpGet("bundle")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResult<Dictionary<string, string>>>> GetBundle([FromQuery] string? culture, CancellationToken ct) =>
        Success(await dispatcher.QueryAsync<GetLocalizationBundleQuery, Dictionary<string, string>>(
            new GetLocalizationBundleQuery(culture), ct));

    // ---------- 管理后台：语言配置 ----------

    /// <summary>系统可用的全部文化（语言 + 国家/地区），供新增语言下拉选择。</summary>
    [HttpGet("admin/cultures")]
    [RequirePermission(LocalizationPermissions.Read)]
    public async Task<ActionResult<ApiResult<CultureOptionDto[]>>> GetAvailableCultures(CancellationToken ct) =>
        Success(await dispatcher.QueryAsync<GetAvailableCulturesQuery, CultureOptionDto[]>(
            new GetAvailableCulturesQuery(), ct));

    [HttpGet("admin/languages")]
    [RequirePermission(LocalizationPermissions.Read)]
    public async Task<ActionResult<ApiResult<LanguageSummaryDto[]>>> GetAdminLanguages(CancellationToken ct) =>
        Success(await dispatcher.QueryAsync<GetLanguagesQuery, LanguageSummaryDto[]>(
            new GetLanguagesQuery(OnlyPublished: false), ct));

    public sealed record LanguageUpsertRequest(
        string Culture,
        string Name,
        string DisplayName,
        string? UniqueSeoCode,
        string? FlagCode,
        bool Rtl,
        bool IsDefault,
        bool Published = true,
        int DisplayOrder = 10);

    [HttpPost("admin/languages")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult<LanguageSummaryDto>>> CreateLanguage([FromBody] LanguageUpsertRequest req, CancellationToken ct)
    {
        try
        {
            var created = await dispatcher.SendAsync<CreateLanguageCommand, LanguageSummaryDto>(new CreateLanguageCommand(
                req.Culture, req.Name, req.DisplayName, req.UniqueSeoCode, req.FlagCode,
                req.Rtl, req.IsDefault, req.Published, req.DisplayOrder), ct);
            return Success(created);
        }
        catch (DomainRuleException ex)
        {
            return Fail<LanguageSummaryDto>(ex.Message);
        }
    }

    [HttpPut("admin/languages/{id:guid}")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult<LanguageSummaryDto>>> UpdateLanguage(Guid id, [FromBody] LanguageUpsertRequest req, CancellationToken ct)
    {
        try
        {
            var updated = await dispatcher.SendAsync<UpdateLanguageCommand, LanguageSummaryDto>(new UpdateLanguageCommand(
                id, req.Name, req.DisplayName, req.UniqueSeoCode, req.FlagCode,
                req.Rtl, req.IsDefault, req.Published, req.DisplayOrder), ct);
            return Success(updated);
        }
        catch (KeyNotFoundException ex)
        {
            return Fail<LanguageSummaryDto>(ex.Message, StatusCodes.Status404NotFound);
        }
        catch (DomainRuleException ex)
        {
            return Fail<LanguageSummaryDto>(ex.Message);
        }
    }

    [HttpDelete("admin/languages/{id:guid}")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult>> DeleteLanguage(Guid id, CancellationToken ct)
    {
        try
        {
            await dispatcher.SendAsync<DeleteLanguageCommand, bool>(new DeleteLanguageCommand(id), ct);
            return Success();
        }
        catch (KeyNotFoundException ex)
        {
            return Fail(ex.Message, StatusCodes.Status404NotFound);
        }
        catch (DomainRuleException ex)
        {
            return Fail(ex.Message);
        }
    }

    // ---------- 管理后台：资源词条 ----------

    [HttpGet("admin/modules")]
    [RequirePermission(LocalizationPermissions.Read)]
    public async Task<ActionResult<ApiResult<string[]>>> GetModules(CancellationToken ct) =>
        Success(await dispatcher.QueryAsync<GetLocalizationModulesQuery, string[]>(
            new GetLocalizationModulesQuery(), ct));

    [HttpGet("admin/resources")]
    [RequirePermission(LocalizationPermissions.Read)]
    public async Task<ActionResult<ApiResult<PagedResult<ResourceItemDto>>>> QueryResources(
        [FromQuery] string culture = "zh-CN",
        [FromQuery] string? moduleId = null,
        [FromQuery] string? keyword = null,
        [FromQuery] bool onlyMissing = false,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int? page = null,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        try
        {
            var effectivePage = page ?? pageIndex;
            var result = await dispatcher.QueryAsync<QueryLocalizationResourcesQuery, PagedResult<ResourceItemDto>>(
                new QueryLocalizationResourcesQuery(culture, moduleId, keyword, onlyMissing, effectivePage, pageSize), ct);
            return SuccessPage(result);
        }
        catch (DomainRuleException ex)
        {
            return Fail<PagedResult<ResourceItemDto>>(ex.Message);
        }
    }

    public sealed record UpsertResourcesRequest(string Culture, UpsertResourceItem[] Items);

    [HttpPut("admin/resources")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult<object>>> UpsertResources([FromBody] UpsertResourcesRequest req, CancellationToken ct)
    {
        try
        {
            var count = await dispatcher.SendAsync<UpsertResourcesCommand, int>(new UpsertResourcesCommand(req.Culture, req.Items, CurrentActor), ct);
            return Success<object>(new { updatedCount = count }, $"已保存 {count} 条词条");
        }
        catch (DomainRuleException ex)
        {
            return Fail<object>(ex.Message);
        }
    }

    public sealed record ResetResourceRequest(string Culture, string ResourceName);

    [HttpPost("admin/resources/reset")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult>> ResetResource([FromBody] ResetResourceRequest req, CancellationToken ct)
    {
        try
        {
            await dispatcher.SendAsync<ResetResourceCommand, bool>(new ResetResourceCommand(req.Culture, req.ResourceName, CurrentActor), ct);
            return Success("已重置为默认值");
        }
        catch (DomainRuleException ex)
        {
            return Fail(ex.Message);
        }
    }

    [HttpDelete("admin/resources/{id:guid}")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult>> DeleteResource(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync<DeleteResourceCommand, bool>(new DeleteResourceCommand(id), ct);
        return Success();
    }

    [HttpPost("admin/resources/sync")]
    [RequirePermission(LocalizationPermissions.Manage)]
    public async Task<ActionResult<ApiResult<object>>> SyncBuiltIn(CancellationToken ct)
    {
        var count = await dispatcher.SendAsync<SyncBuiltInResourcesCommand, int>(new SyncBuiltInResourcesCommand(), ct);
        var msg = count > 0 ? $"已同步 {count} 条内置词条" : "内置词条已是最新";
        return Success<object>(new { syncedCount = count }, msg);
    }

    // ---------- 导入 / 导出（JSON 兼容 BB，XML 兼容 Smartstore） ----------

    [HttpGet("admin/resources/export")]
    [RequirePermission(LocalizationPermissions.ImportExport)]
    public async Task<IActionResult> Export(
        [FromQuery] string culture = "zh-CN",
        [FromQuery] string? moduleId = null,
        [FromQuery] string format = "json",
        CancellationToken ct = default)
    {
        try
        {
            var file = await dispatcher.QueryAsync<ExportLocalizationResourcesQuery, ExportedLocalizationFileDto>(
                new ExportLocalizationResourcesQuery(culture, moduleId, format), ct);
            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (DomainRuleException ex)
        {
            return BadRequest(ApiResult.Fail(ex.Message));
        }
    }

    public sealed record ImportRequest(
        string Culture,
        string? ModuleId,
        string Format,
        string Content,
        bool OverwriteTouched = false);

    [HttpPost("admin/resources/import")]
    [RequirePermission(LocalizationPermissions.ImportExport)]
    public async Task<ActionResult<ApiResult<object>>> Import([FromBody] ImportRequest req, CancellationToken ct)
    {
        try
        {
            var count = await dispatcher.SendAsync<ImportResourcesCommand, int>(new ImportResourcesCommand(
                req.Culture, req.ModuleId, req.Format, req.Content, req.OverwriteTouched, CurrentActor), ct);
            return Success<object>(new { importedCount = count }, $"成功导入 {count} 条词条");
        }
        catch (DomainRuleException ex)
        {
            return Fail<object>(ex.Message);
        }
    }
}
