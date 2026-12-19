using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages.Account.Center;

public partial class Index : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>标签持久化用的用户偏好作用域（Platform.Settings 用户偏好键值存储）。</summary>
    private const string TagsScope = "profile-tags";

    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IModuleFrontendControl Frontend { get; set; } = default!;
    [Inject] private ISlotWidgetStateService SlotState { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    /// <summary>动态 Tab：由模块经 account.center.tabs 插槽贡献，模块卸载后自动消失。</summary>
    internal sealed record AccountTabVm(UiSlotEntry Entry, string Title);

    private List<AccountTabVm> _tabs = [];

    private string? _displayName;
    private string _email = "admin@example.com";
    private string _avatarUrl = AccountStateService.DefaultAvatarUrl;
    private string _signature = "海纳百川，有容乃大";
    private string _phone = "";
    private string _country = "";
    private string _address = "";
    private bool _mfaEnabled;
    private List<string> _roles = [];

    private List<string> _tags = ["模块化架构", ".NET 10", "Ant Design Blazor", "系统管理员"];
    private List<UserOrgVm> _organizations = [];

    private sealed record UserOrgVm(Guid OrganizationId, string Code, string Name, string Description, string Position, bool IsPrimary, DateTime JoinedAtUtc);

    private sealed class AccountProfileVm
    {
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string AvatarUrl { get; set; } = "";
        public string Signature { get; set; } = "";
        public string Phone { get; set; } = "";
        public string Country { get; set; } = "";
        public string Address { get; set; } = "";
        public bool MfaEnabled { get; set; }
        public string[] Roles { get; set; } = [];
        public UserOrgVm[] Organizations { get; set; } = [];
    }

    private bool _inputVisible;
    private string _inputValue = "";

    private bool _editingSignature;
    private string _signatureInput = "";
    private bool _savingSignature;

    /// <summary>ReuseTabs 保活页面：记录上次路由，切回本页时触发数据重载。</summary>
    private string _lastUri = "";

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        Frontend.Changed += OnTabsChanged;
        SlotState.Changed += OnTabsChanged;
        Nav.LocationChanged += OnLocationChanged;
        _lastUri = Nav.Uri;
        await ReloadAsync();
    }

    /// <summary>拉取个人资料 + 标签 + 解析 Tab 插槽（页面首次加载与每次切回时执行）。</summary>
    private async Task ReloadAsync()
    {
        try
        {
            var user = (await AuthState.GetAuthenticationStateAsync()).User;
            _displayName = user.FindFirst("sf_display")?.Value
                ?? user.Identity?.Name;
            _email = user.FindFirst(ClaimTypes.Email)?.Value ?? "admin@example.com";
            _roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct().ToList();
            ResolveTabs(user);

            var http = HttpClientFactory.CreateClient("api");
            var profile = await http.GetDataAsync<AccountProfileVm>("api/account/profile");
            if (profile is not null)
            {
                if (!string.IsNullOrWhiteSpace(profile.DisplayName)) _displayName = profile.DisplayName;
                if (!string.IsNullOrWhiteSpace(profile.Email)) _email = profile.Email;
                if (!string.IsNullOrWhiteSpace(profile.AvatarUrl)) _avatarUrl = profile.AvatarUrl;
                if (!string.IsNullOrWhiteSpace(profile.Signature)) _signature = profile.Signature;
                _phone = profile.Phone;
                _country = profile.Country;
                _address = profile.Address;
                _mfaEnabled = profile.MfaEnabled;
                if (profile.Roles.Length > 0) _roles = [.. profile.Roles];
                _organizations = [.. profile.Organizations];
            }

            await LoadTagsAsync(http);
        }
        catch { /* 保持回退显示 */ }
    }

    /// <summary>
    /// 本页是 ReuseTabs 保活页面（切换 Tab 不销毁组件、OnInitializedAsync 只执行一次），
    /// 在「个人设置」等页面修改资料后切回时，靠路由变化事件重新拉取最新数据。
    /// </summary>
    private void OnLocationChanged(object? sender, EventArgs e)
    {
        var changed = !string.Equals(Nav.Uri, _lastUri, StringComparison.OrdinalIgnoreCase);
        _lastUri = Nav.Uri;
        if (!changed || !Nav.Uri.Contains("/account/center", StringComparison.OrdinalIgnoreCase))
            return;
        _ = InvokeAsync(async () =>
        {
            try
            {
                await ReloadAsync();
                _editingSignature = false;
            }
            catch { /* 模块卸载竞态忽略 */ }
            StateHasChanged();
        });
    }

    /// <summary>从用户偏好存储读取标签；未保存过时保留默认标签。</summary>
    private async Task LoadTagsAsync(HttpClient http)
    {
        try
        {
            var pref = await http.GetDataAsync<PrefVm>($"api/settings/my/{TagsScope}");
            if (pref?.Value is not null)
            {
                var tags = JsonSerializer.Deserialize<List<string>>(pref.Value, JsonOptions);
                if (tags is not null)
                    _tags = tags;
            }
        }
        catch { /* 偏好读取失败保持现状 */ }
    }

    private sealed class PrefVm
    {
        public string Scope { get; set; } = "";
        public string? Value { get; set; }
    }

    /// <summary>新增标签：去重后写回用户偏好存储。</summary>
    private async Task HandleInputConfirm()
    {
        var tag = _inputValue.Trim();
        _inputValue = "";
        _inputVisible = false;
        if (tag.Length == 0 || _tags.Contains(tag))
            return;
        _tags.Add(tag);
        await SaveTagsAsync();
    }

    /// <summary>删除标签并持久化。</summary>
    private async Task RemoveTagAsync(string tag)
    {
        if (!_tags.Remove(tag))
            return;
        await SaveTagsAsync();
    }

    /// <summary>标签落库：PUT /api/settings/my/profile-tags（JSON 数组）。</summary>
    private async Task SaveTagsAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            await http.PutAsJsonAsync($"api/settings/my/{TagsScope}",
                new { value = JsonSerializer.Serialize(_tags, JsonOptions) }, JsonOptions);
        }
        catch { /* 保存失败不阻断 UI，下次编辑会重试 */ }
    }

    /// <summary>签名内联编辑：PUT /api/account/profile（回填现有字段，避免覆盖）。</summary>
    private async Task SaveSignatureAsync()
    {
        if (_savingSignature)
            return;
        var signature = _signatureInput.Trim();
        if (signature == _signature)
        {
            _editingSignature = false;
            return;
        }

        _savingSignature = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync("api/account/profile", new
            {
                displayName = _displayName ?? _email,
                signature,
                country = _country,
                address = _address,
                phone = _phone
            }, JsonOptions);
            if (resp.IsSuccessStatusCode)
                _signature = signature;
            _editingSignature = false;
        }
        catch
        {
            // 保存失败保持编辑态由用户重试
        }
        finally
        {
            _savingSignature = false;
        }
    }

    /// <summary>组织加入时间的展示文案（如「2026/12 加入」）。</summary>
    private static string JoinedText(DateTime joinedAtUtc) =>
        joinedAtUtc == default ? "" : joinedAtUtc.ToLocalTime().ToString("yyyy/MM") + " 加入";

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    private void OnTabsChanged() => _ = InvokeAsync(async () =>
    {
        try
        {
            var user = (await AuthState.GetAuthenticationStateAsync()).User;
            ResolveTabs(user);
        }
        catch { /* 模块卸载竞态忽略 */ }
        StateHasChanged();
    });

    /// <summary>解析 account.center.tabs 插槽：权限过滤 + 启停 + 排序，从组件实例读取 Tab 标题。</summary>
    private void ResolveTabs(ClaimsPrincipal user)
    {
        _tabs = Frontend.GetSlotEntries(KnownSlots.AccountCenterTabs)
            .Where(e => SlotState.IsEnabled(e.EffectiveKey))
            .Where(e => string.IsNullOrWhiteSpace(e.RequiredPermission) ||
                        (user.Identity?.IsAuthenticated == true && user.HasPermission(e.RequiredPermission)))
            .OrderBy(e => SlotState.GetEffectiveOrder(e.EffectiveKey, e.Order))
            .Select(e => new AccountTabVm(e, ResolveTabTitle(e)))
            .ToList();
    }

    private static string ResolveTabTitle(UiSlotEntry entry)
    {
        try
        {
            if (Activator.CreateInstance(entry.ComponentType) is IAccountCenterTab tab &&
                !string.IsNullOrWhiteSpace(tab.TabTitle))
                return tab.TabTitle;
        }
        catch { /* 组件构造失败时回退显示名 */ }
        return entry.DisplayName ?? entry.ComponentType.Name;
    }

    public void Dispose()
    {
        L.Changed -= OnLocalizationChanged;
        Frontend.Changed -= OnTabsChanged;
        SlotState.Changed -= OnTabsChanged;
        Nav.LocationChanged -= OnLocationChanged;
    }

    private void ShowInput()
    {
        _inputVisible = true;
    }
}
