namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 路由优先级约定（对齐 nopCommerce RoutePublisher 的 Priority 语义）。
/// 值越大越先注册、越先被匹配；宿主按降序调用各 Provider 的 RegisterRoutes。
/// </summary>
public static class RoutePriorities
{
    /// <summary>默认路由（宿主内建与常规模块都取此值）。</summary>
    public const int Default = 0;

    /// <summary>覆盖路由：高于默认，用于抢先注册同名路由以覆盖宿主/其它模块。</summary>
    public const int Override = 1;

    /// <summary>兜底路由：大负数，压在最后，避免通配路由抢走精确路由的匹配。</summary>
    public const int Fallback = -1_000_000;
}
