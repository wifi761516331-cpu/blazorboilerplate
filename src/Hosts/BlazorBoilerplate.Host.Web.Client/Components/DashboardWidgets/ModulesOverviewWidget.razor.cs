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
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.DashboardWidgets;

public partial class ModulesOverviewWidget
{
    private sealed record CardVm(string Title, string Description, string Route, string Icon, string Color);

    private bool _loading = true;
    private List<CardVm> _cards = [];

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnChanged;
        Frontend.Changed += OnModulesChanged;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var list = new List<CardVm>
            {
                new(L.T("nav.modules", "模块管理"),
                    L.T("dashboard.card.modules.desc", "运行时热加载与卸载业务模块，无需重启宿主。"),
                    "/modules", "appstore", "#1677ff")
            };

            var resp = await ModulesApi.GetModulesAsync();
            var running = (resp?.Modules ?? [])
                .Where(m => m.Loaded && !string.IsNullOrWhiteSpace(m.ConfigurationRoute))
                .OrderBy(m => m.DisplayOrder)
                .Take(3);

            string[] colors = ["#52c41a", "#13c2c2", "#722ed1"];
            var idx = 0;
            foreach (var m in running)
            {
                list.Add(new CardVm(
                    m.DisplayName,
                    string.IsNullOrWhiteSpace(m.Description) ? $"v{m.Version}" : m.Description,
                    m.ConfigurationRoute!,
                    ResolveIcon(m.Id),
                    colors[idx++ % colors.Length]));
            }
            _cards = list;
        }
        catch
        {
            _cards = [];
        }
        finally
        {
            _loading = false;
        }
    }

    private static string ResolveIcon(string id) => id.ToLowerInvariant() switch
    {
        "identity" => "team",
        "settings" => "setting",
        "tasks" => "clock-circle",
        "auditing" => "audit",
        "files" => "folder",
        "notifications" => "bell",
        "localization" => "global",
        "menus" => "menu",
        "demo" => "experiment",
        _ => "appstore"
    };

    private void OnChanged() => _ = InvokeAsync(StateHasChanged);

    private void OnModulesChanged() => _ = InvokeAsync(async () =>
    {
        await LoadAsync();
        StateHasChanged();
    });

    public void Dispose()
    {
        L.Changed -= OnChanged;
        Frontend.Changed -= OnModulesChanged;
    }
}
