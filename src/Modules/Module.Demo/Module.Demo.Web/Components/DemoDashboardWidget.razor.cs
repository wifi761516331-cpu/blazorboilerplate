using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using AntDesign;
using AntDesign.ProLayout;
using BlazorBoilerplate.Abstractions;

namespace Module.Demo.Web.Components;

public partial class DemoDashboardWidget
{
    [CascadingParameter]
    public SlotContext? SlotContext { get; set; }

    private StatsDto? _stats;

    private sealed record StatsDto(int Total, int Enabled, int Disabled, int Categories, string[] CategoryList, int EventCount, string? LastEvent);

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _stats = await http.GetDataAsync<StatsDto>("api/demo/stats");
        }
        catch { /* 无权限或模块加载中忽略 */ }
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
