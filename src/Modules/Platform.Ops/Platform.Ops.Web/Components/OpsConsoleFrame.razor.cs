using System.Net.Http.Json;
using AntDesign;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Platform.Ops.Web.Components;

public partial class OpsConsoleFrame : ComponentBase
{
    [Parameter, EditorRequired] public string EndpointKey { get; set; } = "";
    [Parameter] public string DefaultTitle { get; set; } = "运维监控";

    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;

    private sealed record OpsEndpointDto(
        string Key,
        string Title,
        string SettingKey,
        string Url,
        string DefaultUrl,
        bool CanEdit);

    private OpsEndpointDto? _endpoint;
    private bool _loading = true;
    private string? _error;
    private bool _canEmbed;
    private int _frameVersion;

    private bool _editVisible;
    private bool _saving;
    private string _editUrl = "";

    protected override async Task OnParametersSetAsync()
    {
        await LoadEndpointAsync();
    }

    private async Task LoadEndpointAsync()
    {
        _loading = true;
        _error = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.GetFromJsonAsync<ApiResult<OpsEndpointDto>>($"/api/ops/endpoints/{Uri.EscapeDataString(EndpointKey)}");
            if (result is { Success: true, Data: not null })
            {
                _endpoint = result.Data;
                _canEmbed = IsSameOrigin(_endpoint.Url);
            }
            else
            {
                _error = result?.Message ?? "加载运维监控配置失败（可能缺少访问权限）";
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            _error = "当前账号无权访问该运维监控面板，请联系管理员分配对应权限。";
        }
        catch (Exception ex)
        {
            _error = $"加载失败：{ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private bool IsSameOrigin(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (url.StartsWith('/')) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var targetUri)) return false;
        if (!Uri.TryCreate(Navigation.BaseUri, UriKind.Absolute, out var currentUri)) return false;
        return string.Equals(targetUri.Scheme, currentUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetUri.Host, currentUri.Host, StringComparison.OrdinalIgnoreCase)
            && targetUri.Port == currentUri.Port;
    }

    private void ReloadFrame() => _frameVersion++;

    private void OpenEditModal()
    {
        _editUrl = _endpoint?.Url ?? "";
        _editVisible = true;
    }

    private async Task SaveUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(_editUrl))
        {
            Message.Warning("地址不能为空");
            return;
        }

        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            using var resp = await client.PutAsJsonAsync(
                $"/api/ops/endpoints/{Uri.EscapeDataString(EndpointKey)}",
                new { Url = _editUrl.Trim() });
            var result = await resp.Content.ReadFromJsonAsync<ApiResult<OpsEndpointDto>>();
            if (result is { Success: true, Data: not null })
            {
                _endpoint = result.Data;
                _canEmbed = IsSameOrigin(_endpoint.Url);
                _frameVersion++;
                _editVisible = false;
                Message.Success("监控地址已更新");
            }
            else
            {
                Message.Error(result?.Message ?? "保存失败");
            }
        }
        catch (Exception ex)
        {
            Message.Error($"保存失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task OpenInNewTab()
    {
        if (string.IsNullOrWhiteSpace(_endpoint?.Url)) return;
        await JS.InvokeVoidAsync("window.open", _endpoint.Url, "_blank", "noopener,noreferrer");
    }
}
