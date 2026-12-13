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

namespace BlazorBoilerplate.Host.Web.Client.Components.DashboardWidgets;

public partial class QuickNavWidget
{
    private sealed record SidebarItem(
        Guid Id, Guid? ParentItemId, string Title, string? SystemName,
        int LinkType, string LinkTarget, string Icon, string Permission,
        int DisplayOrder, bool Published, bool ShowExpanded);

    private sealed record EntryVm(string Title, string Path, string Icon);

    private bool _loading = true;
    private ClaimsPrincipal _user = new(new ClaimsIdentity());
    private List<EntryVm> _entries = [];

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnChanged;
        Frontend.Changed += OnModulesChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var items = await http.GetDataAsync<List<SidebarItem>>("api/menus/sidebar/admin-sidebar") ?? [];
            _entries = items
                .Where(i => i.Published && i.LinkType != 2 && i.LinkType != 3
                         && !string.IsNullOrWhiteSpace(i.LinkTarget)
                         && i.LinkTarget != "/"
                         && (string.IsNullOrWhiteSpace(i.Permission) || (_user.Identity?.IsAuthenticated == true && _user.HasPermission(i.Permission))))
                .OrderBy(i => i.DisplayOrder)
                .Select(i => new EntryVm(i.Title, i.LinkTarget, MapIcon(i.Icon)))
                .ToList();
        }
        catch
        {
            _entries = [];
        }
        finally
        {
            _loading = false;
        }
    }

    private static string MapIcon(string? icon) => (icon?.Trim().ToLowerInvariant()) switch
    {
        "users" or "user" => "user",
        "shield" => "safety-certificate",
        "menus" or "menu" => "menu",
        "gear" or "settings" or "setting" => "setting",
        "audit" => "audit",
        "folder" or "files" => "folder",
        "bell" or "notifications" => "bell",
        "clock" or "tasks" => "clock-circle",
        "global" or "localization" => "global",
        "modules" or "puzzle" => "appstore",
        "experiment" => "experiment",
        null or "" => "link",
        var other => other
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
