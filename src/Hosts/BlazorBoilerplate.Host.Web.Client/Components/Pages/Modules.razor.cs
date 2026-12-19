using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Host.Web.Client;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Components;
using BlazorBoilerplate.Host.Web.Client.Components.Layout;
using BlazorBoilerplate.Host.Web.Client.Components.GlobalHeader;
using BlazorBoilerplate.Host.Web.Client.Components.Slots;
using BlazorBoilerplate.Host.Web.Client.Services;
using AntDesign;
using AntDesign.ProLayout;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages;

public partial class Modules
{
    private ModuleDto[]? _modules;
    private string? _error;
    private string _search = "";
    private string _statusFilter = "all";
    private bool _busy;
    private string? _operatingId;
    private bool _rescanning;
    private bool _loadingAll;
    private bool _showUpload;
    private bool _uploading;
    private bool _showGraph;
    private bool _showAudit;
    private bool _showWidgets;
    private bool _showHiddenWidgets;
    private string? _exportModuleId;
    private string _packConfig = "Debug";
    private bool _loadingSources;
    private string? _packingId;
    private DevSourceListResponse? _devSources;
    private LoadGraphResponse? _graph;
    private ModuleDto? _detailModule;
    private ModuleAuditItemDto[] _auditItems = [];
    private ClaimsPrincipal? _user;

    // ---- 模块配置抽屉 ----
    private bool _showSettings;
    private bool _loadingSettings;
    private bool _savingSettings;
    private ModuleDto? _settingsModule;
    private string? _settingsConfigRoute;
    private ModuleSettingItemDto[] _moduleSettings = [];
    private Dictionary<string, string> _settingDrafts = new(StringComparer.OrdinalIgnoreCase);

    private string GetStringSetting(string key) => _settingDrafts.TryGetValue(key, out var v) ? v : "";
    private bool GetBoolSetting(string key) => string.Equals(GetStringSetting(key), "true", StringComparison.OrdinalIgnoreCase);
    private int GetIntSetting(string key) => int.TryParse(GetStringSetting(key), out var n) ? n : 0;

    private async Task OpenSettingsDrawerAsync(ModuleDto module)
    {
        _settingsModule = module;
        _settingsConfigRoute = module.ConfigurationRoute;
        _moduleSettings = [];
        _settingDrafts = new(StringComparer.OrdinalIgnoreCase);
        _showSettings = true;
        _loadingSettings = true;
        try
        {
            var resp = await Api.GetModuleSettingsAsync(module.Id);
            if (resp is not null)
            {
                _settingsConfigRoute = resp.ConfigurationRoute ?? module.ConfigurationRoute;
                _moduleSettings = resp.Settings;
                foreach (var s in resp.Settings)
                    _settingDrafts[s.Key] = s.Value ?? s.DefaultValue ?? "";
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"读取模块配置失败：{ex.Message}");
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private async Task SaveModuleSettingsAsync()
    {
        if (_settingsModule is null) return;
        _savingSettings = true;
        try
        {
            var (ok, msg) = await Api.SaveModuleSettingsAsync(_settingsModule.Id, _settingDrafts);
            if (ok)
            {
                _ = Message.SuccessAsync(msg);
                _showSettings = false;
            }
            else
            {
                _ = Message.ErrorAsync(msg);
            }
        }
        finally
        {
            _savingSettings = false;
        }
    }

    private async Task ResetModuleSettingsAsync()
    {
        if (_settingsModule is null) return;
        _savingSettings = true;
        try
        {
            var (ok, msg) = await Api.ResetModuleSettingsAsync(_settingsModule.Id);
            if (ok)
            {
                _ = Message.SuccessAsync(msg);
                await OpenSettingsDrawerAsync(_settingsModule);
            }
            else
            {
                _ = Message.ErrorAsync(msg);
            }
        }
        finally
        {
            _savingSettings = false;
        }
    }

    private bool CanManage => _user.HasPermission("Modules.Manage");
    private int TotalCount => _modules?.Length ?? 0;
    private int RunningCount => _modules?.Count(m => m.Loaded) ?? 0;
    private int EssentialCount => _modules?.Count(m => m.IsEssential) ?? 0;
    private int PendingCount => TotalCount - RunningCount;

    private static readonly (string Key, string DefaultName, Func<ModuleDto, bool> Pred)[] GroupMap =
    [
        ("modules.group.core", "系统核心", m => m.IsEssential),
        ("modules.group.extensions", "功能扩展", m => !m.IsEssential),
    ];

    private bool MatchesFilter(ModuleDto m)
    {
        if (_statusFilter == "running" && !m.Loaded) return false;
        if (_statusFilter == "stopped" && m.Loaded) return false;
        if (string.IsNullOrWhiteSpace(_search)) return true;
        var q = _search.Trim();
        return m.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || m.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (m.Publisher?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        FrontendControl.Changed += OnLocalizationChanged;
        SlotState.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await Task.WhenAll(RefreshAsync(), SlotState.LoadAsync());
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        L.Changed -= OnLocalizationChanged;
        FrontendControl.Changed -= OnLocalizationChanged;
        SlotState.Changed -= OnLocalizationChanged;
    }

    private IReadOnlyList<UiSlotEntry> VisibleWidgets =>
        FrontendControl.GetAllSlotEntries()
            .Where(w => _showHiddenWidgets || !w.HideInWidgetList)
            .ToArray();

    private async Task OnWidgetToggleAsync(UiSlotEntry entry, bool enabled)
    {
        var ok = await SlotState.SetEnabledAsync(entry.EffectiveKey, enabled);
        if (ok)
            _ = Message.SuccessAsync(enabled ? $"已启用部件：{entry.DisplayName ?? entry.EffectiveKey}" : $"已停用部件：{entry.DisplayName ?? entry.EffectiveKey}");
        else
            _ = Message.WarningAsync("部件状态已在当前会话生效，但持久化保存失败（请检查系统设置写权限）。");
    }

    private async Task OnWidgetOrderChangedAsync(UiSlotEntry entry, int order)
    {
        var ok = await SlotState.SetOrderAsync(entry.EffectiveKey, order);
        if (ok)
            _ = Message.SuccessAsync($"已更新排序：{entry.DisplayName ?? entry.EffectiveKey} → {order}");
    }

    private async Task OpenUploadModalAsync()
    {
        _showUpload = true;
        if (string.IsNullOrWhiteSpace(_exportModuleId) && _modules is { Length: > 0 })
            _exportModuleId = _modules[0].Id;
        if (_devSources is null)
            await LoadDevSourcesAsync();
    }

    private async Task LoadDevSourcesAsync()
    {
        _loadingSources = true;
        try
        {
            _devSources = await Api.GetDevSourcesAsync();
        }
        finally
        {
            _loadingSources = false;
        }
    }

    private async Task ExportSelectedModuleAsync()
    {
        if (string.IsNullOrWhiteSpace(_exportModuleId)) return;
        _packingId = "__export__";
        try
        {
            var (ok, fileName, bytes, err) = await Api.ExportInstalledAsync(_exportModuleId);
            if (ok && bytes is { Length: > 0 })
            {
                await JS.InvokeVoidAsync("sfAdmin.downloadFile", fileName, "application/zip", Convert.ToBase64String(bytes));
                _ = Message.SuccessAsync($"已导出模块包：{fileName}");
            }
            else
            {
                _ = Message.ErrorAsync($"导出失败：{err}");
            }
        }
        finally
        {
            _packingId = null;
        }
    }

    private async Task DevPackZipAsync(DevSourceModuleDto src)
    {
        _packingId = src.Id + ":zip";
        try
        {
            var (ok, fileName, bytes, msg) = await Api.DevPackZipAsync(src.Id, _packConfig);
            if (ok && bytes is { Length: > 0 })
            {
                await JS.InvokeVoidAsync("sfAdmin.downloadFile", fileName, "application/zip", Convert.ToBase64String(bytes));
                _ = Message.SuccessAsync($"已编译并打包：{fileName}");
            }
            else
            {
                _ = Message.ErrorAsync($"打包失败：{msg}");
            }
        }
        finally
        {
            _packingId = null;
        }
    }

    private async Task DevPackInstallAsync(DevSourceModuleDto src)
    {
        _packingId = src.Id + ":install";
        try
        {
            var (ok, msg) = await Api.DevPackInstallAsync(src.Id, _packConfig);
            if (ok)
            {
                _ = Message.SuccessAsync(msg);
                await RefreshAsync();
                await LoadDevSourcesAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"编译安装失败：{msg}");
            }
        }
        finally
        {
            _packingId = null;
        }
    }

    private static TagColor PlacementColor(UiSlotPlacement placement) => placement switch
    {
        UiSlotPlacement.Prepend => TagColor.Cyan,
        UiSlotPlacement.Replace => TagColor.Orange,
        _ => TagColor.GeekBlue
    };

    private async Task RefreshAsync()
    {
        _busy = true;
        _error = null;
        try
        {
            var resp = await Api.GetModulesAsync();
            _modules = resp?.Modules ?? [];
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Locked)
        {
            _error = "系统尚未安装（API 返回 423），请先访问 /setup 完成安装向导。";
            _modules = [];
        }
        catch (Exception ex)
        {
            _error = $"无法连接后端 API（默认 http://localhost:5100）：{ex.Message}";
            _modules = [];
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RescanAsync()
    {
        _rescanning = true;
        try
        {
            var (ok, msg) = await Api.RescanAsync();
            if (ok) _ = Message.SuccessAsync(msg);
            else _ = Message.ErrorAsync(msg);
            await RefreshAsync();
        }
        finally { _rescanning = false; }
    }

    private async Task LoadAllAsync()
    {
        _loadingAll = true;
        try
        {
            var (ok, msg, loadedIds) = await Api.LoadAllAsync();
            if (ok)
            {
                await Task.WhenAll(loadedIds.Select(id => FrontendControl.LoadOneAsync(id)));
                _ = Message.SuccessAsync(msg);
            }
            else
            {
                _ = Message.ErrorAsync(msg);
            }
            await RefreshAsync();
        }
        finally { _loadingAll = false; }
    }

    private async Task OnUploadZipAsync(InputFileChangeEventArgs e)
    {
        var file = e.File;
        if (file is null) return;
        if (!file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            _ = Message.ErrorAsync("仅支持 .zip 格式的模块包");
            return;
        }

        _uploading = true;
        try
        {
            await using var stream = file.OpenReadStream(maxAllowedSize: 100 * 1024 * 1024);
            var (ok, msg) = await Api.UploadAsync(stream, file.Name);
            if (ok)
            {
                _showUpload = false;
                _ = Message.SuccessAsync(msg);
                await RefreshAsync();
            }
            else
            {
                _ = Message.ErrorAsync(msg);
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"上传失败：{ex.Message}");
        }
        finally { _uploading = false; }
    }

    private async Task OpenLoadGraphAsync()
    {
        _showGraph = true;
        _graph = null;
        try { _graph = await Api.GetLoadGraphAsync(); }
        catch (Exception ex) { _ = Message.ErrorAsync($"获取依赖图失败：{ex.Message}"); }
    }

    private async Task OpenAuditAsync()
    {
        _showAudit = true;
        try { _auditItems = await Api.GetAuditAsync(); }
        catch (Exception ex) { _ = Message.ErrorAsync($"获取操作日志失败：{ex.Message}"); }
    }

    private async Task Load(ModuleDto m)
    {
        _busy = true;
        _operatingId = m.Id;
        StateHasChanged();
        try
        {
            var (ok, msg) = await Api.LoadAsync(m.Id);
            if (ok)
            {
                var frontendTask = FrontendControl.LoadOneAsync(m.Id);
                var refreshTask = RefreshAsync();
                // 并行执行，分别 await 取值：不用 .Result（避免顺序调整后变真死锁）。
                var frontendLoaded = await frontendTask;
                await refreshTask;
                _ = Message.SuccessAsync(frontendLoaded
                    ? $"模块 {m.DisplayName} 已加载，端点、菜单与前端页面已热上线"
                    : $"模块 {m.DisplayName} 后端已加载");
            }
            else
            {
                _ = Message.ErrorAsync($"加载失败：{msg}");
            }
        }
        finally
        {
            _operatingId = null;
            _busy = false;
        }
    }

    private async Task Unload(ModuleDto m)
    {
        _busy = true;
        _operatingId = m.Id;
        StateHasChanged();
        try
        {
            var (ok, msg) = await Api.UnloadAsync(m.Id);
            if (ok)
            {
                await Task.WhenAll(FrontendControl.UnloadOneAsync(m.Id), RefreshAsync());
                _ = Message.SuccessAsync($"模块 {m.DisplayName} 已卸载，前端页面与菜单已同步下线");
            }
            else
            {
                _ = Message.ErrorAsync($"卸载失败：{msg}");
            }
        }
        finally
        {
            _operatingId = null;
            _busy = false;
        }
    }

    private static BadgeStatus StateBadge(string state) => state switch
    {
        "Running" => BadgeStatus.Success,
        "Failed" => BadgeStatus.Error,
        "Loading" or "Unloading" => BadgeStatus.Processing,
        _ => BadgeStatus.Default
    };

    private string StateText(string state) => state switch
    {
        "Running" => L.T("modules.state.running", "运行中"),
        "Failed" => L.T("modules.state.failed", "失败"),
        "Loading" => L.T("modules.state.loading", "加载中"),
        "Unloading" => L.T("modules.state.unloading", "卸载中"),
        "Discovered" => L.T("modules.state.discovered", "已发现"),
        "Installed" => L.T("modules.state.installed", "已安装"),
        _ => state
    };

    private static string ModuleIcon(string id) => id switch
    {
        "settings" or "Platform.Settings" => "setting",
        "identity" => "user",
        "menus" => "menu",
        "auditing" => "audit",
        "files" => "folder",
        "notifications" => "bell",
        "tasks" => "clock-circle",
        "localization" => "global",
        _ => "appstore"
    };
}
