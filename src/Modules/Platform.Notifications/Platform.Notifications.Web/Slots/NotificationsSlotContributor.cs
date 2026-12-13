using Platform.Notifications.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Notifications.Web.Slots;

/// <summary>向宿主顶栏贡献通知铃铛部件，并注册模块自治样式（模块卸载时自动移除）。</summary>
public sealed class NotificationsSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots)
    {
        slots.Add(KnownSlots.LayoutTopbarBeforeAvatar, typeof(TopbarNoticeSlot), new UiSlotOptions
        {
            Key = "notifications.topbar-bell",
            DisplayName = "顶栏通知中心",
            Description = "在顶部工具栏展示未读消息数与快速通知弹窗。",
            Order = 10
        });
        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "notifications.styles",
            Order = 100,
            HideInWidgetList = true
        });
    }
}
