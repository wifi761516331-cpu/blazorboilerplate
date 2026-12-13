using System.Net.Http.Json;
using AntDesign.ProLayout;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>双端站点配置运行时服务：启动时从 api/settings 拉取，保存设置时即时同步并通知布局重渲染。</summary>
public sealed class ClientSiteSettingsService(
    IHttpClientFactory httpClientFactory,
    IOptions<ProSettings> proSettings) : ISiteSettingsService
{
    private bool _loaded;

    public string SiteTitle { get; private set; } = proSettings.Value.Title ?? "轻搭平台";
    public string Copyright { get; private set; } = "2026 轻搭平台";
    public string NavTheme { get; private set; } = proSettings.Value.NavTheme ?? "dark";
    public string Layout { get; private set; } = proSettings.Value.Layout ?? "side";
    public string PrimaryColor { get; private set; } = proSettings.Value.PrimaryColor ?? "daybreak";

    public event Action? Changed;

    private sealed class SettingItem
    {
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var http = httpClientFactory.CreateClient("api");
            var page = await http.GetPagedAsync<SettingItem>(ODataQueryUrl.Build("api/settings", 1, 200), ct);
            var any = false;
            foreach (var item in page.Items)
            {
                if (ApplyInternal(item.Key, item.Value))
                    any = true;
            }
            if (any)
                Changed?.Invoke();
        }
        catch
        {
            // 未登录或设置模块未加载时保持 ProSettings 默认值
        }
    }

    public void Apply(string key, string value)
    {
        if (ApplyInternal(key, value))
            Changed?.Invoke();
    }

    private bool ApplyInternal(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        switch (key)
        {
            case "Platform.SiteTitle":
                SiteTitle = v;
                proSettings.Value.Title = v;
                return true;
            case "Platform.Copyright":
                Copyright = v;
                return true;
            case "Platform.NavTheme":
                NavTheme = v;
                proSettings.Value.NavTheme = v;
                return true;
            case "Platform.Layout":
                Layout = v;
                proSettings.Value.Layout = v;
                return true;
            case "Platform.PrimaryColor":
                PrimaryColor = v;
                proSettings.Value.PrimaryColor = v;
                return true;
            default:
                return false;
        }
    }
}

