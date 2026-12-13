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
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.DashboardWidgets;

public partial class RuntimeStatusWidget
{
    private bool _loading = true;
    private int _moduleCount;
    private int _loadedCount;
    private string? _displayName;

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnChanged;
        Frontend.Changed += OnModulesChanged;
        var auth = await AuthState.GetAuthenticationStateAsync();
        _displayName = auth.User.FindFirst("sf_display")?.Value ?? auth.User.Identity?.Name;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var resp = await ModulesApi.GetModulesAsync();
            _moduleCount = resp?.Modules.Length ?? 0;
            _loadedCount = resp?.Modules.Count(m => m.Loaded) ?? 0;
        }
        catch { }
        finally
        {
            _loading = false;
        }
    }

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
