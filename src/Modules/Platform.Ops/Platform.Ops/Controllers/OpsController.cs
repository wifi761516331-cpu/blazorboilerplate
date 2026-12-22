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
        // 全部使用同源相对路径，由 Web 宿主 YARP 反向代理转发；不写死 localhost/独立域名，
        // 这样部署到服务器后外网只需访问主站一个地址，面板不会因直连地址解析失败而打不开。
        ["cluster"] = new("cluster", "集群拓扑 (Headlamp)", "ops.clusterUrl", "/headlamp/c/main/map", "Platform.Ops.Cluster.Read"),
        ["eventbus"] = new("eventbus", "事件总线 (CAP)", "ops.eventBusUrl", "/cap/index.html#/nodes", "Platform.Ops.EventBus.Read"),
        ["tracing"] = new("tracing", "链路追踪 (Aspire)", "ops.tracingUrl", "/aspire/structuredlogs", "Platform.Ops.Tracing.Read")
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
        // 升级兼容：历史版本把面板地址存成了 http://aspire.localhost:8080/... 等本机直连地址，
        // 部署到服务器后外网无法访问，这里自动回退到同源代理默认路径。
        var url = string.IsNullOrWhiteSpace(configured) || IsLegacyDirectUrl(configured.Trim())
            ? meta.DefaultUrl
            : configured.Trim();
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

        // 强制同源相对路径：确保 iframe 一定经 Web 宿主 YARP 转发并受权限策略保护，
        // 避免保存外网直连地址后绕过代理（面板在别的机器时请改 OPS_*_URL 上游配置）。
        if (!url.StartsWith('/') || url.StartsWith("//"))
            return Fail<OpsEndpointDto>("地址必须是以 / 开头的同源相对路径（如 /headlamp/c/main/map）；面板不在本机时请配置 OPS_*_URL 环境变量由后端转发");

        await settings.SetStringAsync(meta.SettingKey, url, ct);

        return Success(new OpsEndpointDto(meta.Key, meta.Title, meta.SettingKey, url, meta.DefaultUrl, true));
    }

    /// <summary>识别旧版直连本机面板的地址（这类地址在服务器上外网不可用）。</summary>
    private static bool IsLegacyDirectUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase);
    }
}
