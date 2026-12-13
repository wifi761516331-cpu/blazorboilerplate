using Platform.Localization.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Localization.Web.Slots;

/// <summary>向宿主顶栏贡献多语言切换部件，并注册模块自治样式（模块卸载时自动移除）。</summary>
public sealed class LocalizationSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots)
    {
        slots.Add(KnownSlots.LayoutTopbarEnd, typeof(TopbarLanguageSlot), new UiSlotOptions
        {
            Key = "localization.topbar-switcher",
            DisplayName = "顶栏语言切换",
            Description = "在顶部栏最右侧提供多语言快速切换下拉菜单。",
            Order = 10
        });
        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "localization.styles",
            Order = 100,
            HideInWidgetList = true
        });
    }
}
