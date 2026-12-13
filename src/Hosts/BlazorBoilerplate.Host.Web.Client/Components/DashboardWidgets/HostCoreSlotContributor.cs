using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Components.DashboardWidgets;

/// <summary>
/// 宿主核心工作台内置部件注册器（参考 Smartstore AdminDashboardLayoutProvider）：
/// 工作台所有核心卡片均作为标准部件注册至 KnownSlots.DashboardGrid，支持自定义显隐、12 列宽度与排序。
/// </summary>
public sealed class HostCoreSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots)
    {
        slots.Add(KnownSlots.DashboardGrid, typeof(ModulesOverviewWidget), new UiSlotOptions
        {
            Key = "core.dashboard.modules-overview",
            DisplayName = "核心模块一览",
            Description = "动态展示已运行的核心业务模块快捷卡片。",
            Order = 10,
            ColSpan = 12
        });

        slots.Add(KnownSlots.DashboardGrid, typeof(QuickNavWidget), new UiSlotOptions
        {
            Key = "core.dashboard.quick-nav",
            DisplayName = "快捷入口",
            Description = "根据当前用户权限与已加载模块自动生成快捷导航按钮。",
            Order = 20,
            ColSpan = 8
        });

        slots.Add(KnownSlots.DashboardGrid, typeof(RuntimeStatusWidget), new UiSlotOptions
        {
            Key = "core.dashboard.runtime-status",
            DisplayName = "运行状态",
            Description = "展示框架版本、Server/WASM 模式、活跃模块数与当前时区。",
            Order = 30,
            ColSpan = 4
        });
    }
}

