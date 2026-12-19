using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web.Client.Auth;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages;

/// <summary>工作台交互逻辑：Smartstore 风格 12 列部件网格，加载用户信息、模块统计与可自定义工作台布局。</summary>
public partial class Dashboard
{
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;

    private ClaimsPrincipal _user = new(new ClaimsIdentity());
    private int _moduleCount;
    private int _loadedCount;
    private string? _displayName;
    private string _avatarUrl = "/assets/avatar.svg";
    private bool _showCustomize;

    private sealed class DashboardProfileDto { public string? DisplayName { get; set; } public string? AvatarUrl { get; set; } }

    private string Greeting => L.ToLocalTime(DateTime.UtcNow).Hour switch
    {
        < 12 => L.T("dashboard.greeting.morning", "上午好"),
        < 18 => L.T("dashboard.greeting.afternoon", "下午好"),
        _ => L.T("dashboard.greeting.evening", "晚上好")
    };

    private IReadOnlyList<UiSlotEntry> AllGridWidgets =>
        FrontendControl.GetSlotEntries(KnownSlots.DashboardGrid)
            .Where(e => string.IsNullOrWhiteSpace(e.RequiredPermission) ||
                        (_user.Identity?.IsAuthenticated == true && _user.HasPermission(e.RequiredPermission)))
            .OrderBy(e => SlotState.GetEffectiveOrder(e.EffectiveKey, e.Order))
            .ToArray();

    private IReadOnlyList<UiSlotEntry> ActiveGridWidgets =>
        AllGridWidgets
            .Where(e => SlotState.IsEnabled(e.EffectiveKey))
            .ToArray();

    private sealed record GridWidgetPlacement(UiSlotEntry Entry, int Span);

    /// <summary>
    /// 按行自动补齐 12 列网格：当某个部件被卸载或隐藏导致同行剩余列数不足 12 时，
    /// 自动把该行最后一个部件补齐至 12 列，避免右侧留白。
    /// </summary>
    private IReadOnlyList<GridWidgetPlacement> BalancedGridWidgets
    {
        get
        {
            var active = ActiveGridWidgets;
            if (active.Count == 0)
                return [];

            var result = new List<GridWidgetPlacement>(active.Count);
            var row = new List<(UiSlotEntry Entry, int Span)>();
            var rowSum = 0;

            void FlushRow()
            {
                if (row.Count == 0) return;
                var remainder = 12 - rowSum;
                for (var i = 0; i < row.Count; i++)
                {
                    var span = row[i].Span + (i == row.Count - 1 && remainder > 0 ? remainder : 0);
                    result.Add(new GridWidgetPlacement(row[i].Entry, span));
                }
                row.Clear();
                rowSum = 0;
            }

            foreach (var entry in active)
            {
                var span = SlotState.GetEffectiveColSpan(entry.EffectiveKey, entry.ColSpan);
                if (rowSum > 0 && rowSum + span > 12)
                    FlushRow();
                row.Add((entry, span));
                rowSum += span;
                if (rowSum >= 12)
                    FlushRow();
            }
            FlushRow();
            return result;
        }
    }

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnStateChanged;
        FrontendControl.Changed += OnStateChanged;
        SlotState.Changed += OnStateChanged;

        var auth = await AuthState.GetAuthenticationStateAsync();
        _user = auth.User;
        _displayName = _user.FindFirst("sf_display")?.Value ?? _user.Identity?.Name;

        try
        {
            var status = await SetupApi.GetStatusAsync();
            if (status is { Installed: false })
            {
                Nav.NavigateTo("/setup", replace: true);
                return;
            }
        }
        catch { /* API 不可用时正常展示 */ }

        await Task.WhenAll(SlotState.LoadAsync(), LoadModuleCountsAsync(), LoadUserProfileAsync());
    }

    private async Task LoadUserProfileAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var profile = await http.GetDataAsync<DashboardProfileDto>("api/account/profile");
            if (!string.IsNullOrWhiteSpace(profile?.AvatarUrl))
                _avatarUrl = profile.AvatarUrl;
            if (!string.IsNullOrWhiteSpace(profile?.DisplayName))
                _displayName = profile.DisplayName;
        }
        catch { /* 保持默认头像 */ }
    }

    private async Task LoadModuleCountsAsync()
    {
        try
        {
            var modules = await ModulesApi.GetModulesAsync();
            if (modules is not null)
            {
                _moduleCount = modules.Modules.Length;
                _loadedCount = modules.Modules.Count(m => m.Loaded);
            }
        }
        catch { /* 模块接口不可用时保持计数为 0 */ }
    }

    private async Task ToggleWidgetAsync(UiSlotEntry entry, bool enabled)
    {
        await SlotState.SetEnabledAsync(entry.EffectiveKey, enabled);
    }

    private async Task SetColSpanAsync(UiSlotEntry entry, int span)
    {
        await SlotState.SetColSpanAsync(entry.EffectiveKey, span);
    }

    private async Task SetOrderAsync(UiSlotEntry entry, int order)
    {
        await SlotState.SetOrderAsync(entry.EffectiveKey, order);
    }

    private async Task ResetLayoutAsync()
    {
        var keys = AllGridWidgets.Select(w => w.EffectiveKey).ToArray();
        await SlotState.ResetOverridesAsync(keys);
        _ = Message.SuccessAsync("已恢复工作台默认布局");
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        L.Changed -= OnStateChanged;
        FrontendControl.Changed -= OnStateChanged;
        SlotState.Changed -= OnStateChanged;
    }
}
