namespace BlazorBoilerplate.Abstractions;

/// <summary>已知插槽区域元数据（供「插槽部件」管理页与可视化预览使用，参考 nopCommerce AdminWidgetZones 与 Smartstore KnownZones）。</summary>
public sealed record SlotZoneInfo(
    string Name,
    string DisplayName,
    string Category,
    string Description,
    bool PreviewDisabled = false);

/// <summary>
/// 全站强类型已知插槽（Widget Zone）常量目录：
/// 模块实现 <see cref="IUiSlotContributor"/> 时直接引用本类常量，避免手写魔法字符串拼错。
/// </summary>
public static class KnownSlots
{
    // ── 全局布局（AdminLayout）──
    /// <summary>模块自治样式表注入区（不可见区域，禁止预览框）。</summary>
    public const string LayoutStyles = "layout.styles";
    /// <summary>顶部工具栏左侧（折叠与刷新按钮之后）。</summary>
    public const string LayoutTopbarStart = "layout.topbar.start";
    /// <summary>顶部工具栏右侧、用户头像之前（如通知铃铛）。</summary>
    public const string LayoutTopbarBeforeAvatar = "layout.topbar.before-avatar";
    /// <summary>顶部工具栏最右侧（如语言切换器）。</summary>
    public const string LayoutTopbarEnd = "layout.topbar.end";
    /// <summary>主内容区底部、页脚之前。</summary>
    public const string LayoutFooterBefore = "layout.footer.before";
    /// <summary>页面最底部、页脚版权之后。</summary>
    public const string LayoutFooterAfter = "layout.footer.after";

    // ── 工作台（Dashboard）──
    /// <summary>工作台顶部横幅区（欢迎语上方）。</summary>
    public const string DashboardTop = "dashboard.top";
    /// <summary>工作台 12 列部件网格区（参考 Smartstore AdminDashboardLayout，模块可注册带 ColSpan 的部件卡片）。</summary>
    public const string DashboardGrid = "dashboard.grid";
    /// <summary>工作台快捷卡片之后。</summary>
    public const string DashboardStatsAfter = "dashboard.stats.after";
    /// <summary>工作台中部扩展部件区。</summary>
    public const string DashboardMiddle = "dashboard.middle";
    /// <summary>工作台底部扩展部件区（模块可在此挂载 KPI / 监控 / 待办卡片）。</summary>
    public const string DashboardBottom = "dashboard.bottom";

    // ── 认证页（Login）──
    /// <summary>登录表单上方。</summary>
    public const string LoginBefore = "login.before";
    /// <summary>登录表单下方（如第三方 OAuth / SSO 登录按钮）。</summary>
    public const string LoginAfter = "login.after";

    // ── 业务页面扩展区 ──
    /// <summary>模块中心顶部操作栏扩展按钮。</summary>
    public const string ModulesToolbar = "modules.toolbar";
    /// <summary>系统设置页顶部提示/扩展区。</summary>
    public const string SettingsTop = "settings.top";
    /// <summary>系统设置页底部扩展区。</summary>
    public const string SettingsBottom = "settings.bottom";

    // ── 个人中心（AccountCenter）──
    /// <summary>个人中心 Tab 贡献插槽：实现 <see cref="IAccountCenterTab"/> 的插件组件各占一个 Tab，模块卸载后 Tab 自动消失。</summary>
    public const string AccountCenterTabs = "account.center.tabs";
    /// <summary>个人中心「文章」Tab 内容区（科技资讯插件挂载点）。</summary>
    [Obsolete("改用 AccountCenterTabs 动态 Tab 插槽")]
    public const string AccountCenterArticles = "account.center.articles";
    /// <summary>个人中心「应用」Tab 内容区（可操作模块卡片插件挂载点）。</summary>
    [Obsolete("改用 AccountCenterTabs 动态 Tab 插槽")]
    public const string AccountCenterApps = "account.center.apps";
    /// <summary>个人中心「项目」Tab 内容区（SkillHub 技能卡片插件挂载点）。</summary>
    [Obsolete("改用 AccountCenterTabs 动态 Tab 插槽")]
    public const string AccountCenterProjects = "account.center.projects";

    /// <summary>全站所有已知插槽清单（供插槽部件管理与 DevTools 索引）。</summary>
    public static IReadOnlyList<SlotZoneInfo> All { get; } =
    [
        new(LayoutStyles, "全局样式注入", "全局布局", "模块自治 CSS 样式表挂载点（系统内部区域）", PreviewDisabled: true),
        new(LayoutTopbarStart, "顶栏左侧扩展", "全局布局", "顶部栏折叠/刷新按钮之后的扩展入口"),
        new(LayoutTopbarBeforeAvatar, "顶栏头像前", "全局布局", "顶部栏右侧、用户头像前的功能图标区（如通知中心）"),
        new(LayoutTopbarEnd, "顶栏最右侧", "全局布局", "顶部栏最右侧工具区（如语言切换）"),
        new(LayoutFooterBefore, "页脚上方", "全局布局", "页面底部、页脚版权之前的全局横幅区"),
        new(LayoutFooterAfter, "页面最底部", "全局布局", "页脚版权之后的页面最底部扩展区"),
        new(DashboardTop, "工作台顶部", "工作台", "工作台页面最顶部的公告或状态条区域"),
        new(DashboardGrid, "工作台部件网格", "工作台", "12 列响应式工作台部件网格（支持自定义显隐、列宽与排序）"),
        new(DashboardStatsAfter, "工作台卡片后", "工作台", "工作台核心卡片下方、主内容区之前的扩展区"),
        new(DashboardMiddle, "工作台中部部件", "工作台", "工作台中部的模块化业务部件区"),
        new(DashboardBottom, "工作台底部部件", "工作台", "工作台底部的模块化仪表盘部件区"),
        new(LoginBefore, "登录表单前", "认证页", "登录卡片上方的公告或品牌提示区"),
        new(LoginAfter, "登录表单后", "认证页", "登录按钮下方的扩展区（如第三方登录 / SSO）"),
        new(ModulesToolbar, "模块中心工具栏", "业务页面", "模块中心右上角操作按钮扩展区"),
        new(SettingsTop, "系统设置顶部", "业务页面", "系统设置页顶部扩展区"),
        new(SettingsBottom, "系统设置底部", "业务页面", "系统设置页底部扩展区"),
        new(AccountCenterTabs, "个人中心 Tab", "个人中心", "个人中心动态标签页插槽（实现 IAccountCenterTab 的插件各占一个 Tab）"),
        new(AccountCenterArticles, "个人中心-文章区", "个人中心", "（旧版）文章 Tab 的插件内容区"),
        new(AccountCenterApps, "个人中心-应用区", "个人中心", "（旧版）应用 Tab 的插件内容区"),
        new(AccountCenterProjects, "个人中心-项目区", "个人中心", "（旧版）项目 Tab 的插件内容区")
    ];
}
