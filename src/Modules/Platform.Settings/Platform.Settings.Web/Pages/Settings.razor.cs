using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Settings.Web.Pages;

/// <summary>
/// 系统设置管理页交互逻辑（code-behind）。
/// 提示与错误统一走 IMessageService。
/// </summary>
public partial class Settings
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;
    [Inject] private ISiteSettingsService SiteSettings { get; set; } = default!;

    private static readonly HashSet<string> ReadOnlyKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Platform.AdminEmail",
        "Platform.DbProvider",
        "Platform.InstalledAt"
    };

    private static readonly ODataTableSource<SettingDto> DataSource = new(
        "api/settings", new(["Key", "Value"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected SettingDto[] _settings = [];
    protected Dictionary<string, string> _drafts = new();
    protected string? _fatalError;
    protected bool _loading = true;
    protected string _search = "";
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;
    protected bool _showCreate;
    protected bool _creating;
    protected string _newKey = "";
    protected string _newValue = "";

    protected bool Can(string perm) => _user.HasPermission(perm);
    protected static bool IsReadOnlyKey(string key) => ReadOnlyKeys.Contains(key);

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task RefreshAsync() => await LoadAsync();

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var filters = string.IsNullOrWhiteSpace(_search)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_search, "Key", "Value") };
            var paged = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters));
            _settings = [.. paged.Items];
            _total = (int)paged.TotalCount;
            _drafts = _settings.ToDictionary(s => s.Key, s => s.Value);
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _settings = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _settings = [];
            _total = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task OnSearchAsync()
    {
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnTableChangeAsync(QueryModel<SettingDto> query)
    {
        _pageIndex = query.PageIndex;
        _pageSize = query.PageSize;
        _sorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _columnFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadAsync();
    }

    protected string GetDraft(string key) =>
        _drafts.TryGetValue(key, out var v) ? v : "";

    protected void SetDraft(string key, string value) => _drafts[key] = value ?? "";

    protected bool IsChanged(string key) =>
        _drafts.TryGetValue(key, out var draft) && _settings.Any(s => s.Key == key && s.Value != draft);

    protected bool HasChanges() =>
        _settings.Any(s => _drafts.TryGetValue(s.Key, out var draft) && draft != s.Value);

    protected int ChangedCount() =>
        _settings.Count(s => _drafts.TryGetValue(s.Key, out var draft) && draft != s.Value);

    protected void OpenCreate()
    {
        _newKey = "";
        _newValue = "";
        _showCreate = true;
    }

    protected async Task CreateAsync()
    {
        if (string.IsNullOrWhiteSpace(_newKey))
        {
            _ = Message.WarningAsync("请输入设置键名");
            return;
        }
        _creating = true;
        try
        {
            if (await PutAsync(_newKey.Trim(), _newValue ?? ""))
            {
                _showCreate = false;
                _ = Message.SuccessAsync($"已新增设置项：{_newKey.Trim()}");
                await LoadAsync();
            }
        }
        finally
        {
            _creating = false;
        }
    }

    protected async Task SaveAllAsync()
    {
        var changed = _settings.Where(s => !IsReadOnlyKey(s.Key) && _drafts.TryGetValue(s.Key, out var draft) && draft != s.Value).ToList();
        var ok = 0;
        foreach (var s in changed)
        {
            if (await PutAsync(s.Key, _drafts[s.Key]))
            {
                ApplyToProSettings(s.Key, _drafts[s.Key]);
                ok++;
            }
        }
        _ = Message.SuccessAsync($"已保存 {ok}/{changed.Count} 项");
        await LoadAsync();
    }

    protected async Task SaveAsync(SettingDto setting)
    {
        if (await PutAsync(setting.Key, _drafts[setting.Key]))
        {
            ApplyToProSettings(setting.Key, _drafts[setting.Key]);
            _ = Message.SuccessAsync($"已保存：{setting.Key}");
            await LoadAsync();
        }
    }

    private void ApplyToProSettings(string key, string value)
    {
        SiteSettings.Apply(key, value);
    }

    private async Task<bool> PutAsync(string key, string value)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.PutApiAsync($"api/settings/{Uri.EscapeDataString(key)}", new { value });
            if (result.Success)
                return true;

            _ = Message.ErrorAsync($"保存失败：{result.Message}");
            return false;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"保存失败：{ex.Message}");
            return false;
        }
    }

    protected sealed class SettingDto
    {
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
    }
}
