using Platform.Settings.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Settings.Web;

/// <summary>Platform.Settings 插槽贡献者：注册模块自治样式。</summary>
public sealed class SettingsSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "settings.styles",
            Order = 100,
            HideInWidgetList = true
        });
}
