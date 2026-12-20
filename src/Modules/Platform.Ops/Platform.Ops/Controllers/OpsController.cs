using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;

namespace Platform.Ops.Controllers;

/// <summary>
/// 运维监控面板配置接口：
/// 按面板标识返回可配置的访问地址，所有接口严格校验登录态与对应 RBAC 权限。
/// </summary>
[ApiController]
[Route("api/ops")]
public sealed class OpsController(ISettingsService settings) : PlatformControllerBase
{
    private sealed record OpsEndpointMeta(
        string Key,
        string Title,
        string SettingKey,
        string DefaultUrl,
        string ReadPermission);

    private static readonly Dictionary<string, OpsEndpointMeta> Endpoints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cluster"] = new("cluster", "集群拓扑 (Headlamp)", "ops.clusterUrl", "/headlamp/c/main/map", "Platform.Ops.Cluster.Read"),
        ["eventbus"] = new("eventbus", "事件总线 (CAP)", "ops.eventBusUrl", "/cap/index.html#/nodes", "Platform.Ops.EventBus.Read"),
        ["tracing"] = new("tracing", "链路追踪 (Aspire)", "ops.tracingUrl", "http://aspire.localhost:8080/structuredlogs", "Platform.Ops.Tracing.Read")
    };

    public sealed record OpsEndpointDto(
        string Key,
        string Title,
        string SettingKey,
        string Url,
        string DefaultUrl,
        bool CanEdit);

    public sealed record UpdateEndpointInput(string Url);

    [HttpGet("endpoints/{key}")]
    public async Task<ActionResult<ApiResult<OpsEndpointDto>>> GetEndpoint(string key, CancellationToken ct = default)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Fail<OpsEndpointDto>("请先登录后访问", StatusCodes.Status401Unauthorized);

        if (!Endpoints.TryGetValue(key.Trim(), out var meta))
            return Fail<OpsEndpointDto>($"未知的运维监控项：{key}", StatusCodes.Status404NotFound);

        if (!User.HasPermission(meta.ReadPermission))
            return Fail<OpsEndpointDto>($"缺少权限：{meta.ReadPermission}", StatusCodes.Status403Forbidden);

        var configured = await settings.GetStringAsync(meta.SettingKey, ct);
        var url = string.IsNullOrWhiteSpace(configured) ? meta.DefaultUrl : configured.Trim();
        var canEdit = User.HasPermission("Platform.Ops.Config.Write");

        return Success(new OpsEndpointDto(meta.Key, meta.Title, meta.SettingKey, url, meta.DefaultUrl, canEdit));
    }

    [HttpPut("endpoints/{key}")]
    [RequirePermission("Platform.Ops.Config.Write")]
    public async Task<ActionResult<ApiResult<OpsEndpointDto>>> UpdateEndpoint(
        string key,
        [FromBody] UpdateEndpointInput input,
        CancellationToken ct = default)
    {
        if (!Endpoints.TryGetValue(key.Trim(), out var meta))
            return Fail<OpsEndpointDto>($"未知的运维监控项：{key}", StatusCodes.Status404NotFound);

        var url = (input.Url ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(url))
            return Fail<OpsEndpointDto>("地址不能为空");

        if (!url.StartsWith('/') && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Fail<OpsEndpointDto>("地址必须以 /、http:// 或 https:// 开头");

        await settings.SetStringAsync(meta.SettingKey, url, ct);

        return Success(new OpsEndpointDto(meta.Key, meta.Title, meta.SettingKey, url, meta.DefaultUrl, true));
    }
}
