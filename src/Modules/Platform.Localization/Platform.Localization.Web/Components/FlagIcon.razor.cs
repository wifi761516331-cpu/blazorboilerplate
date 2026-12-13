using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using static Microsoft.AspNetCore.Components.Web.RenderMode;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using AntDesign;
using AntDesign.ProLayout;

namespace Platform.Localization.Web.Components;

public partial class FlagIcon
{
    [Parameter] public string? Code { get; set; }
    [Parameter] public int Width { get; set; } = 20;
    [Parameter] public int Height { get; set; } = 14;

    private bool _failed;
    private string Normalized => (Code ?? "").Trim().ToUpperInvariant();

    private void OnError() => _failed = true;
}
