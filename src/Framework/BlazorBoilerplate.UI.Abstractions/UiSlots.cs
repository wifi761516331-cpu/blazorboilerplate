namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 插槽部件相对宿主默认内容（ChildContent）的放置方式（参考 Smartstore Widget.Prepend / ReplaceContent）。
/// </summary>
public enum UiSlotPlacement
{
    /// <summary>追加在默认内容之后（默认）。</summary>
    Append = 0,
    /// <summary>插入在默认内容之前。</summary>
    Prepend = 1,
    /// <summary>替换宿主插槽内的默认内容。</summary>
    Replace = 2
}

/// <summary>
/// 传递给插槽部件的级联上下文（参考 nopCommerce AdditionalData 与 Smartstore WidgetContext）。
/// 部件内可通过 <c>[CascadingParameter] public SlotContext? SlotContext { get; set; }</c> 接收宿主数据。
/// </summary>
public sealed record SlotContext(string SlotName, string WidgetKey, object? Model = null);

/// <summary>
/// 插槽部件注册选项（融合 Smartstore Widget 元数据与 nopCommerce IWidgetPlugin 能力）。
/// </summary>
public sealed class UiSlotOptions
{
    /// <summary>部件唯一键（用于去重、启停控制与排序覆盖；留空时默认取组件全名）。</summary>
    public string? Key { get; init; }

    /// <summary>管理后台展示名称。</summary>
    public string? DisplayName { get; init; }

    /// <summary>管理后台功能说明。</summary>
    public string? Description { get; init; }

    /// <summary>同插槽内排序值（升序）。</summary>
    public int Order { get; init; }

    /// <summary>相对插槽默认内容的放置方式（Append / Prepend / Replace）。</summary>
    public UiSlotPlacement Placement { get; init; } = UiSlotPlacement.Append;

    /// <summary>所需权限码（非空时仅对具备该权限的用户渲染）。</summary>
    public string? RequiredPermission { get; init; }

    /// <summary>是否在「插槽部件」管理列表中隐藏（参考 nopCommerce HideInWidgetList，如样式表注入等技术性插槽）。</summary>
    public bool HideInWidgetList { get; init; }

    /// <summary>在 12 列网格插槽（如 dashboard.grid）中的默认列宽（1～12，默认 12 整行）。</summary>
    public int ColSpan { get; init; } = 12;
}

/// <summary>
/// 页面插槽（Widget Zone）集合。模块通过 <see cref="IUiSlotContributor"/> 向宿主页面的
/// 具名插槽注册 Blazor 组件；宿主在对应位置渲染 &lt;Slot Name="…" /&gt;。
/// </summary>
public interface IUiSlotCollection
{
    /// <summary>向指定插槽注册一个组件类型（向后兼容简写，按 order 升序排列）。</summary>
    void Add(string slotName, Type componentType, int order = 0);

    /// <summary>向指定插槽注册带完整元数据的部件。</summary>
    void Add(string slotName, Type componentType, UiSlotOptions options)
        => Add(slotName, componentType, options.Order);

    /// <summary>一次向多个插槽注册同一部件（参考 Smartstore RegisterWidget(string[] zones)）。</summary>
    void Add(IEnumerable<string> slotNames, Type componentType, UiSlotOptions options)
    {
        foreach (var zone in slotNames)
        {
            if (!string.IsNullOrWhiteSpace(zone))
                Add(zone, componentType, options);
        }
    }
}

/// <summary>
/// 模块 UI 贡献者：宿主加载模块程序集（前端 RCL 或后端程序集）时实例化并调用一次。
/// 实现类必须有无参公共构造函数。
/// </summary>
public interface IUiSlotContributor
{
    /// <summary>注册本模块的插槽组件。</summary>
    void Contribute(IUiSlotCollection slots);
}

/// <summary>
/// 个人中心 Tab 贡献契约：注册到 <see cref="KnownSlots.AccountCenterTabs"/> 插槽的组件实现本接口声明 Tab 标题。
/// 模块卸载后其 Tab 随插槽条目一起消失，宿主不写死任何业务 Tab。
/// </summary>
public interface IAccountCenterTab
{
    /// <summary>Tab 显示标题（如「文章」「应用」「项目」）。</summary>
    string TabTitle { get; }
}

/// <summary>插槽部件注册项（运行时完整描述）。</summary>
public sealed record UiSlotEntry(
    string SlotName,
    Type ComponentType,
    int Order = 0,
    string? Key = null,
    string? DisplayName = null,
    string? Description = null,
    string? ModuleId = null,
    UiSlotPlacement Placement = UiSlotPlacement.Append,
    string? RequiredPermission = null,
    bool HideInWidgetList = false,
    int ColSpan = 12)
{
    /// <summary>生效的唯一键（未显式指定时回退为 SlotName + ComponentType.FullName）。</summary>
    public string EffectiveKey => string.IsNullOrWhiteSpace(Key)
        ? $"{SlotName}:{ComponentType.FullName}"
        : Key;
}

/// <summary>
/// 运行时插槽部件状态服务（参考 nopCommerce WidgetSettings 与 Smartstore DevTools WidgetZoneFilter）：
/// 负责部件启用/禁用状态、运行时排序覆盖的持久化（写入 Platform.Settings），以及页面插槽可视化预览开关。
/// </summary>
public interface ISlotWidgetStateService
{
    /// <summary>是否开启「插槽区域可视化预览」模式（页面上高亮显示所有可见插槽名称与部件数量）。</summary>
    bool PreviewZones { get; }

    /// <summary>启停、排序或预览开关变化时触发。</summary>
    event Action? Changed;

    /// <summary>从后端配置加载已保存的禁用列表与排序覆盖（幂等）。</summary>
    Task LoadAsync(CancellationToken ct = default);

    /// <summary>判断指定部件是否处于启用状态。</summary>
    bool IsEnabled(string widgetKey);

    /// <summary>获取部件的最终生效排序（有覆盖值则取覆盖值，否则取默认排序）。</summary>
    int GetEffectiveOrder(string widgetKey, int defaultOrder);

    /// <summary>切换指定部件的启用/禁用状态并持久化。</summary>
    Task<bool> SetEnabledAsync(string widgetKey, bool enabled, CancellationToken ct = default);

    /// <summary>设置或清除指定部件的自定义排序并持久化。</summary>
    Task<bool> SetOrderAsync(string widgetKey, int? order, CancellationToken ct = default);

    /// <summary>获取部件在 12 列网格中的最终列宽（1～12）。</summary>
    int GetEffectiveColSpan(string widgetKey, int defaultColSpan);

    /// <summary>设置或清除指定部件在 12 列网格中的自定义列宽并持久化。</summary>
    Task<bool> SetColSpanAsync(string widgetKey, int? colSpan, CancellationToken ct = default);

    /// <summary>重置指定部件集合的显隐、排序与列宽覆盖为默认值。</summary>
    Task<bool> ResetOverridesAsync(IEnumerable<string> widgetKeys, CancellationToken ct = default);

    /// <summary>切换页面插槽区域可视化预览模式。</summary>
    void TogglePreviewZones(bool? enabled = null);
}

