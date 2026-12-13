using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using static Microsoft.AspNetCore.Components.Web.RenderMode;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web;
using BlazorBoilerplate.Host.Web.Components;
using BlazorBoilerplate.Host.Web.Services;
using BlazorBoilerplate.Host.Web.Client;
using BlazorBoilerplate.Host.Web.Client.Services;
using AntDesign;
using AntDesign.ProLayout;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Components;

public partial class FrontendFallback
{
    private readonly FallbackMarker _marker = new();

    [Parameter]
    public string? Slug { get; set; }

    [CascadingParameter]
    public FallbackMarker? Marker { get; set; }

    public sealed record FallbackMarker;
}
