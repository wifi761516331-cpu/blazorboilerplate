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

public partial class App
{
    /// <summary>
    /// 渲染模式配置（appsettings.json RenderMode）：
    /// - Auto（默认）：首屏 InteractiveServer 秒开，WASM 缓存就绪后无缝切换客户端；
    /// - Server：纯 InteractiveServer；
    /// - WebAssembly：纯客户端 WASM（关闭预渲染，直接由浏览器运行时加载）。
    /// </summary>
    private IComponentRenderMode EffectiveRenderMode => (Config["RenderMode"] ?? "Auto").Trim().ToLowerInvariant() switch
    {
        "server" => InteractiveServer,
        "webassembly" or "wasm" => new InteractiveWebAssemblyRenderMode(prerender: false),
        _ => new InteractiveAutoRenderMode(prerender: false)
    };
}
