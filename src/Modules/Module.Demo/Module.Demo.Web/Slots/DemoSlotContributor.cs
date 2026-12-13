using Module.Demo.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Module.Demo.Web.Slots;

/// <summary>
/// 开发示例插槽贡献者（标准部件注册参考）：
/// 演示向工作台底部与顶栏左侧注册受权限控制的业务部件，同时注册隐藏式模块样式表。
/// </summary>
public sealed class DemoSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots)
    {
        slots.Add(KnownSlots.DashboardGrid, typeof(DemoDashboardWidget), new UiSlotOptions
        {
            Key = "demo.dashboard-stats",
            DisplayName = "开发示例 · 工作台统计部件",
            Description = "在工作台 12 列网格中展示示例模块 KPI 与 ChannelBus 最新事件摘要。",
            Order = 40,
            ColSpan = 6,
            Placement = UiSlotPlacement.Append,
            RequiredPermission = "Demo.Read"
        });

        slots.Add(KnownSlots.LayoutTopbarStart, typeof(DemoTopbarBadge), new UiSlotOptions
        {
            Key = "demo.topbar-shortcut",
            DisplayName = "开发示例 · 顶栏快捷入口",
            Description = "在顶部工具栏左侧注入直达 /demo 的快捷标签。",
            Order = 10,
            Placement = UiSlotPlacement.Append,
            RequiredPermission = "Demo.Read"
        });

        slots.Add(KnownSlots.LayoutStyles, typeof(ModuleStyles), new UiSlotOptions
        {
            Key = "demo.styles",
            Order = 100,
            HideInWidgetList = true
        });
    }
}
