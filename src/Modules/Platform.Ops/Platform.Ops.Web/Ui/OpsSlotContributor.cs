using BlazorBoilerplate.Abstractions;
using Platform.Ops.Web.Components;

namespace Platform.Ops.Web;

/// <summary>Platform.Ops 插槽贡献者：向宿主注册模块自治样式表。</summary>
public sealed class OpsSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "ops.styles",
            Order = 100,
            HideInWidgetList = true
        });
}
