using Platform.Apps.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Apps.Web.Slots;

/// <summary>把可操作模块卡片挂到个人中心「应用」Tab。</summary>
public sealed class AppsSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.AccountCenterTabs, typeof(OperableAppsTab), new UiSlotOptions
        {
            Key = "apps.account-center.tab",
            DisplayName = "应用中心",
            Description = "展示当前用户可操作的模块",
            Order = 10
        });
}
