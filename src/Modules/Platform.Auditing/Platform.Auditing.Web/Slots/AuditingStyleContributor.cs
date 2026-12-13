using Platform.Auditing.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Auditing.Web.Slots;

/// <summary>向宿主 layout.styles 插槽贡献本模块自治样式（模块卸载时自动移除）。</summary>
public sealed class AuditingStyleContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "auditing.styles",
            Order = 100,
            HideInWidgetList = true
        });
}
