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
using BlazorBoilerplate.Abstractions;

namespace Platform.Localization.Web.Components;

public partial class TopbarLanguageSlot
{
    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        await L.InitializeAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task HandleSelectLang(MenuItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Key))
            return;

        await L.SetCultureAsync(item.Key);
        var label = L.Languages.FirstOrDefault(l =>
            string.Equals(l.Culture, item.Key, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? item.Key;
        _ = MessageService.SuccessAsync($"{L.T("header.languageSwitched", "已切换界面语言")}：{label} ({item.Key})");
    }

    public void Dispose()
    {
        L.Changed -= OnLocalizationChanged;
    }
}
