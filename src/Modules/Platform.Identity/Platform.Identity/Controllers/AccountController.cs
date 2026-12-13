using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Platform.Identity.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Controllers;

/// <summary>
/// 当前登录用户的个人中心与个人设置 API（纯薄 HTTP 适配器，仅注入 IDispatcher，严格限定操作当前登录账号）：
/// - GET/PUT /api/account/profile          基本资料 + 安全状态 + 外部绑定 + 所属组织机构
/// - POST/GET /api/account/avatar          头像上传与读取（经 IAvatarStorage 自治存储于 data/avatars）
/// - POST /api/account/change-password     校验旧密码并修改密码
/// - PUT /api/account/security             密保手机 / 密保问题 / 备用邮箱 / MFA 开关
/// - PUT/DELETE /api/account/bindings/{p}  钉钉 / 企业微信 / GitHub 绑定与解绑
/// </summary>
[ApiController]
[Authorize]
[Route("api/account")]
public sealed class AccountController(IDispatcher dispatcher) : SmartControllerBase
{
    private (string? Email, string? UserIdRaw) GetCurrentUserClaims() => (
        User.FindFirstValue(ClaimTypes.Email),
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"));

    private Task<Guid?> ResolveCurrentUserIdAsync(CancellationToken ct)
    {
        var (email, userIdRaw) = GetCurrentUserClaims();
        return dispatcher.QueryAsync<ResolveCurrentUserQuery, Guid?>(
            new ResolveCurrentUserQuery(email, userIdRaw), ct);
    }

    /// <summary>返回系统内置全量真实国家/地区列表（基于 .NET RegionInfo，去重并按名称排序，中国置顶）。</summary>
    [HttpGet("regions")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResult<RegionItem[]>>> GetRegions(CancellationToken ct)
    {
        var list = await dispatcher.QueryAsync<ListRegionsQuery, RegionItem[]>(new ListRegionsQuery(), ct);
        return Success(list);
    }

    [HttpGet("profile")]
    public async Task<ActionResult<ApiResult<AccountProfileDto>>> GetProfile(CancellationToken ct)
    {
        var (email, userIdRaw) = GetCurrentUserClaims();
        var profile = await dispatcher.QueryAsync<GetAccountProfileQuery, AccountProfileDto?>(
            new GetAccountProfileQuery(email, userIdRaw), ct);
        return profile is null
            ? Fail<AccountProfileDto>("未登录或用户不存在", StatusCodes.Status401Unauthorized)
            : Success(profile);
    }

    public sealed record UpdateProfileInput(string DisplayName, string? Signature, string? Country, string? Address, string? Phone);

    [HttpPut("profile")]
    public async Task<ActionResult<ApiResult<object>>> UpdateProfile([FromBody] UpdateProfileInput input, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail<object>("未登录或用户不存在", StatusCodes.Status401Unauthorized);
        if (string.IsNullOrWhiteSpace(input.DisplayName))
            return Fail<object>("显示名不能为空");

        var displayName = await dispatcher.SendAsync<UpdateAccountProfileCommand, string>(
            new UpdateAccountProfileCommand(userId.Value, input.DisplayName, input.Signature, input.Country, input.Address, input.Phone), ct);

        return Success<object>(new { displayName });
    }

    [HttpPost("avatar")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ActionResult<ApiResult<object>>> UploadAvatar(IFormFile file, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail<object>("未登录或用户不存在", StatusCodes.Status401Unauthorized);
        if (file is null || file.Length == 0)
            return Fail<object>("请选择要上传的头像图片");
        if (file.Length > 2 * 1024 * 1024)
            return Fail<object>("头像图片大小不能超过 2 MB");

        try
        {
            await using var stream = file.OpenReadStream();
            var avatarUrl = await dispatcher.SendAsync<UploadAccountAvatarCommand, string>(
                new UploadAccountAvatarCommand(userId.Value, file.FileName, stream), ct);
            return Success<object>(new { avatarUrl });
        }
        catch (DomainRuleException ex)
        {
            return Fail<object>(ex.Message);
        }
    }

    [HttpGet("avatar/{fileName}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetAvatar(string fileName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains("..") || fileName.Contains('/') || fileName.Contains('\\'))
            return BadRequest();

        var file = await dispatcher.QueryAsync<GetAvatarFileQuery, AvatarFileResult?>(
            new GetAvatarFileQuery(fileName), ct);
        if (file is null)
            return NotFound();

        Response.Headers.CacheControl = "public, max-age=3600";
        return File(file.Stream, file.ContentType);
    }

    public sealed record ChangePasswordInput(string CurrentPassword, string NewPassword);

    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResult>> ChangePassword([FromBody] ChangePasswordInput input, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail("未登录或用户不存在", StatusCodes.Status401Unauthorized);

        try
        {
            await dispatcher.SendAsync(
                new ChangeAccountPasswordCommand(userId.Value, input.CurrentPassword, input.NewPassword), ct);
            return Success();
        }
        catch (DomainRuleException ex)
        {
            return Fail(ex.Message);
        }
    }

    public sealed record UpdateSecurityInput(
        string? Phone,
        string? BackupEmail,
        string? SecurityQuestion,
        string? SecurityAnswer,
        bool? MfaEnabled);

    [HttpPut("security")]
    public async Task<ActionResult<ApiResult<AccountSecurityResult>>> UpdateSecurity([FromBody] UpdateSecurityInput input, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail<AccountSecurityResult>("未登录或用户不存在", StatusCodes.Status401Unauthorized);

        var result = await dispatcher.SendAsync<UpdateAccountSecurityCommand, AccountSecurityResult>(
            new UpdateAccountSecurityCommand(userId.Value, input.Phone, input.BackupEmail, input.SecurityQuestion, input.SecurityAnswer, input.MfaEnabled), ct);

        return Success(result);
    }

    public sealed record BindExternalInput(string AccountName);

    [HttpPut("bindings/{provider}")]
    public async Task<ActionResult<ApiResult<ExternalBindingItem>>> BindExternal(string provider, [FromBody] BindExternalInput input, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail<ExternalBindingItem>("未登录或用户不存在", StatusCodes.Status401Unauthorized);

        try
        {
            var binding = await dispatcher.SendAsync<BindExternalAccountCommand, ExternalBindingItem>(
                new BindExternalAccountCommand(userId.Value, provider, input.AccountName), ct);
            return Success(binding);
        }
        catch (DomainRuleException ex)
        {
            return Fail<ExternalBindingItem>(ex.Message);
        }
    }

    [HttpDelete("bindings/{provider}")]
    public async Task<ActionResult<ApiResult>> UnbindExternal(string provider, CancellationToken ct)
    {
        var userId = await ResolveCurrentUserIdAsync(ct);
        if (userId is null) return Fail("未登录或用户不存在", StatusCodes.Status401Unauthorized);

        await dispatcher.SendAsync(new UnbindExternalAccountCommand(userId.Value, provider), ct);
        return Success();
    }
}
