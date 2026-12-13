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

namespace BlazorBoilerplate.Host.Web.Client.Components.Layout;

public partial class ThemeSettingDrawer
{
    private static readonly (string Hex, string Name)[] Palette =
    [
        ("#1677ff", "拂晓蓝"),
        ("#f5222d", "薄暮"),
        ("#fa541c", "火山"),
        ("#faad14", "日暮"),
        ("#13c2c2", "明青"),
        ("#52c41a", "极光绿"),
        ("#2f54eb", "极客蓝"),
        ("#722ed1", "酱紫")
    ];

    private bool _visible;

    protected override void OnInitialized()
    {
        ThemeService.Changed += OnThemeChanged;
        L.Changed += OnThemeChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
            await ApplyDomThemeAsync();
    }

    private async Task SaveAsync(Action<UserThemePreference> mutate)
    {
        var ok = await ThemeService.UpdateAsync(mutate);
        await ApplyDomThemeAsync();
        if (!ok)
            _ = Message.WarningAsync("外观已在当前页生效，但保存到服务器失败");
    }

    private async Task ResetAsync()
    {
        await ThemeService.ResetAsync();
        await ApplyDomThemeAsync();
        _ = Message.SuccessAsync("已恢复默认外观配置");
    }

    private async Task ApplyDomThemeAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("sfAdmin.applyTheme", ThemeService.Current.PrimaryColor, ThemeService.Current.ColorWeak);
        }
        catch { /* 预渲染阶段忽略 */ }
    }

    private void OnThemeChanged() => _ = InvokeAsync(async () =>
    {
        await ApplyDomThemeAsync();
        StateHasChanged();
    });

    public void Dispose()
    {
        ThemeService.Changed -= OnThemeChanged;
        L.Changed -= OnThemeChanged;
    }
}
