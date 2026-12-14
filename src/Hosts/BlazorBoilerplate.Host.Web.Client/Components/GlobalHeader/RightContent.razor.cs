using System.Net.Http.Json;
using System.Security.Claims;
using AntDesign;
using AntDesign.ProLayout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Client.Components.GlobalHeader;

public partial class RightContent
{
    private string _displayName = "管理员";
    private string _avatarUrl = AccountStateService.DefaultAvatarUrl;
    private ClaimsPrincipal _user = new(new ClaimsIdentity());

    private List<AutoCompleteDataItem<string>> DefaultOptions =>
    [
        new() { Label = L.T("nav.dashboard", "仪表盘"), Value = "/" },
        new() { Label = L.T("nav.modules", "模块管理"), Value = "/modules" },
        new() { Label = L.T("identity.users.title", "用户管理"), Value = "/users" },
        new() { Label = L.T("identity.roles.title", "角色管理"), Value = "/roles" },
        new() { Label = L.T("menus.title", "菜单管理"), Value = "/menus" },
        new() { Label = L.T("settings.title", "系统设置"), Value = "/settings" },
        new() { Label = L.T("auditing.title", "审计日志"), Value = "/audit" },
        new() { Label = L.T("tasks.title", "定时任务"), Value = "/tasks" },
        new() { Label = L.T("files.title", "文件管理"), Value = "/files" },
        new() { Label = L.T("notifications.title", "通知消息"), Value = "/notifications" },
        new() { Label = L.T("localization.title", "语言管理"), Value = "/localization" },
        new() { Label = L.T("nav.account.center", "个人中心"), Value = "/account/center" },
        new() { Label = L.T("nav.account.settings", "个人设置"), Value = "/account/settings" }
    ];

    private AvatarMenuItem[] AvatarMenuItems =>
    [
        new() { Key = "center", IconType = "user", Option = L.T("nav.account.center", "个人中心") },
        new() { Key = "account-settings", IconType = "setting", Option = L.T("nav.account.settings", "个人设置") },
        new() { IsDivider = true },
        new() { Key = "logout", IconType = "logout", Option = L.T("nav.logout", "退出登录") }
    ];

    [Inject] protected NavigationManager NavigationManager { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] protected IJSRuntime JS { get; set; } = default!;
    [Inject] protected ILocalizationService L { get; set; } = default!;
    [Inject] protected IModuleFrontendControl Frontend { get; set; } = default!;
    [Inject] protected ISlotWidgetStateService SlotState { get; set; } = default!;
    [Inject] protected IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] protected AccountStateService AccountState { get; set; } = default!;

    private sealed class MiniProfileDto { public string? DisplayName { get; set; } public string? AvatarUrl { get; set; } }

    private bool HasSlot(string slotName) =>
        SlotState.PreviewZones ||
        Frontend.GetSlotEntries(slotName).Any(e =>
            SlotState.IsEnabled(e.EffectiveKey) &&
            (string.IsNullOrWhiteSpace(e.RequiredPermission) ||
             (_user.Identity?.IsAuthenticated == true && _user.HasPermission(e.RequiredPermission))));

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        ClassMapper.Clear().Add("right");
        L.Changed += OnLocalizationChanged;
        Frontend.Changed += OnLocalizationChanged;
        SlotState.Changed += OnLocalizationChanged;
        AccountState.Changed += OnAvatarChanged;

        var state = await AuthState.GetAuthenticationStateAsync();
        _user = state.User;
        _displayName = _user.FindFirst("sf_display")?.Value
            ?? _user.Identity?.Name
            ?? L.T("common.admin", "管理员");

        await L.InitializeAsync();
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var profile = await http.GetDataAsync<MiniProfileDto>("api/account/profile");
            if (!string.IsNullOrWhiteSpace(profile?.AvatarUrl))
                AccountState.SetAvatarUrl(profile.AvatarUrl);
            if (!string.IsNullOrWhiteSpace(profile?.DisplayName))
                _displayName = profile.DisplayName;
        }
        catch { /* 保持默认头像与名称 */ }

        _avatarUrl = AccountState.AvatarUrl;
    }

    private void OnAvatarChanged() => _ = InvokeAsync(() =>
    {
        _avatarUrl = AccountState.AvatarUrl;
        StateHasChanged();
    });

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    private void OpenHelp() => NavigationManager.NavigateTo("/modules");

    public async Task HandleSelectUser(MenuItem item)
    {
        switch (item.Key)
        {
            case "center":
                NavigationManager.NavigateTo("/account/center");
                break;
            case "account-settings":
                NavigationManager.NavigateTo("/account/settings");
                break;
            case "logout":
                await JS.InvokeVoidAsync("sfAdmin.postJson", "/api/webauth/logout", new { });
                NavigationManager.NavigateTo("/login", forceLoad: true);
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            L.Changed -= OnLocalizationChanged;
            Frontend.Changed -= OnLocalizationChanged;
            SlotState.Changed -= OnLocalizationChanged;
            AccountState.Changed -= OnAvatarChanged;
        }
        base.Dispose(disposing);
    }
}
