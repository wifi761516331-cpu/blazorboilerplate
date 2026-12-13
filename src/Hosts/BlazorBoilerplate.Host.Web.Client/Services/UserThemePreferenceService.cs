using System.Net.Http.Json;
using System.Text.Json;
using AntDesign.ProLayout;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>用户个人外观主题偏好模型（按用户 ID 持久化至 api/settings/my/theme）。</summary>
public sealed class UserThemePreference
{
    public string NavTheme { get; set; } = "dark";
    public string PrimaryColor { get; set; } = "#1677ff";
    public string Layout { get; set; } = "side";
    public string ContentWidth { get; set; } = "Fluid";
    public bool FixedHeader { get; set; }
    public bool FixSiderbar { get; set; } = true;
    public bool SplitMenus { get; set; }
    public bool HeaderRender { get; set; } = true;
    public bool FooterRender { get; set; } = true;
    public bool MenuRender { get; set; } = true;
    public bool MenuHeaderRender { get; set; } = true;
    public bool ColorWeak { get; set; }
}

/// <summary>
/// 双端（Server / WASM）用户外观主题偏好服务：
/// - 启动时先回退系统默认（SiteSettings / ProSettings），再加载当前用户的个人覆盖（GET api/settings/my/theme）；
/// - 任何修改实时同步到 ProSettings 并持久化到后端，刷新 F5 或跨设备登录自动还原。
/// </summary>
public sealed class UserThemePreferenceService(
    IHttpClientFactory httpClientFactory,
    IOptions<ProSettings> proSettings,
    ISiteSettingsService siteSettings)
{
    private const string Endpoint = "api/settings/my/theme";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private bool _loaded;
    private bool _hasUserOverride;

    public UserThemePreference Current { get; private set; } = BuildDefaults(proSettings.Value, siteSettings);
    public event Action? Changed;

    private sealed class PreferenceResponse
    {
        public string? Value { get; set; }
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;
        _loaded = true;
        Current = BuildDefaults(proSettings.Value, siteSettings);

        try
        {
            var http = httpClientFactory.CreateClient("api");
            var resp = await http.GetDataAsync<PreferenceResponse>(Endpoint, ct);
            if (!string.IsNullOrWhiteSpace(resp?.Value))
            {
                var parsed = JsonSerializer.Deserialize<UserThemePreference>(resp.Value, JsonOptions);
                if (parsed is not null)
                {
                    Current = parsed;
                    _hasUserOverride = true;
                }
            }
        }
        catch
        {
            // 未登录或设置模块未加载时保持系统默认
        }

        SyncToProSettings();
        Changed?.Invoke();
    }

    /// <summary>当全局系统设置变更且用户未自定义过个人偏好时，同步最新系统默认。</summary>
    public void SyncFromSiteDefaultsIfNotOverridden()
    {
        if (_hasUserOverride) return;
        Current = BuildDefaults(proSettings.Value, siteSettings);
        SyncToProSettings();
        Changed?.Invoke();
    }

    public async Task<bool> UpdateAsync(Action<UserThemePreference> mutate, CancellationToken ct = default)
    {
        mutate(Current);
        _hasUserOverride = true;
        SyncToProSettings();
        Changed?.Invoke();
        return await PersistAsync(ct);
    }

    public async Task<bool> ResetAsync(CancellationToken ct = default)
    {
        _hasUserOverride = false;
        Current = BuildDefaults(proSettings.Value, siteSettings);
        SyncToProSettings();
        Changed?.Invoke();

        try
        {
            var http = httpClientFactory.CreateClient("api");
            var resp = await http.DeleteAsync(Endpoint, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private void SyncToProSettings()
    {
        var p = proSettings.Value;
        p.NavTheme = Current.NavTheme;
        p.PrimaryColor = Current.PrimaryColor;
        p.Layout = Current.Layout;
        p.ContentWidth = Current.ContentWidth;
        p.FixedHeader = Current.FixedHeader;
        p.FixSiderbar = Current.FixSiderbar;
        p.SplitMenus = Current.SplitMenus;
        p.HeaderRender = Current.HeaderRender;
        p.FooterRender = Current.FooterRender;
        p.MenuRender = Current.MenuRender;
        p.MenuHeaderRender = Current.MenuHeaderRender;
        p.ColorWeak = Current.ColorWeak;
    }

    private async Task<bool> PersistAsync(CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            var http = httpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync(Endpoint, new { value = json }, JsonOptions, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static UserThemePreference BuildDefaults(ProSettings pro, ISiteSettingsService site) => new()
    {
        NavTheme = string.IsNullOrWhiteSpace(site.NavTheme) ? (pro.NavTheme ?? "dark") : site.NavTheme,
        PrimaryColor = NormalizeColor(string.IsNullOrWhiteSpace(site.PrimaryColor) ? pro.PrimaryColor : site.PrimaryColor),
        Layout = string.IsNullOrWhiteSpace(site.Layout) ? (pro.Layout ?? "side") : site.Layout,
        ContentWidth = string.IsNullOrWhiteSpace(pro.ContentWidth) ? "Fluid" : pro.ContentWidth,
        FixedHeader = pro.FixedHeader,
        FixSiderbar = pro.FixSiderbar,
        SplitMenus = pro.SplitMenus,
        HeaderRender = pro.HeaderRender,
        FooterRender = pro.FooterRender,
        MenuRender = pro.MenuRender,
        MenuHeaderRender = pro.MenuHeaderRender,
        ColorWeak = pro.ColorWeak
    };

    private static string NormalizeColor(string? color) => (color?.Trim().ToLowerInvariant()) switch
    {
        null or "" or "daybreak" => "#1677ff",
        "dust" => "#f5222d",
        "volcano" => "#fa541c",
        "sunset" => "#faad14",
        "cyan" => "#13c2c2",
        "green" => "#52c41a",
        "geekblue" => "#2f54eb",
        "purple" => "#722ed1",
        var hex => hex
    };
}

