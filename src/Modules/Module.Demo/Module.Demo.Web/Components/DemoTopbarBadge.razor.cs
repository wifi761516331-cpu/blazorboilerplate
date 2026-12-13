using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using AntDesign;
using AntDesign.ProLayout;
using BlazorBoilerplate.Abstractions;

namespace Module.Demo.Web.Components;

public partial class DemoTopbarBadge
{
    protected override void OnInitialized() => L.Changed += OnLocalizationChanged;
    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);
    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
