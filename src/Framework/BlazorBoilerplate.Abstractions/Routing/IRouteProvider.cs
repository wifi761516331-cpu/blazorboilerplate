using Microsoft.AspNetCore.Routing;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 全局路由提供者（nopCommerce IRouteProvider 范式）：
/// 模块实现本接口贡献自己的端点与页面权限规则；宿主在端点构建阶段扫描全部已加载模块程序集，
/// 按 Priority 降序调用 RegisterRoutes，并聚合 PagePermissions 作为 SSR 页面守卫依据。
/// 模块由此控制全局路由与访问规则，无需改动宿主。
/// </summary>
public interface IRouteProvider
{
    /// <summary>注册端点（Razor 页 / Minimal API / Controller 路由均可）。</summary>
    void RegisterRoutes(IEndpointRouteBuilder endpoints);

    /// <summary>
    /// 路由优先级（nopCommerce RoutePublisher 语义）：按降序注册，先注册者优先命中。
    /// 沿用 nopCommerce 的取值约定：
    /// <list type="bullet">
    ///   <item><description>0 = 默认路由（宿主与常规模块）；</description></item>
    ///   <item><description>正数（如 1）= 抢先注册以覆盖宿主/其它模块的同名路由；</description></item>
    ///   <item><description>大负数（如 -1000000）= 通用/通配兜底路由，压在最后避免抢匹配。</description></item>
    /// </list>
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// 模块声明的页面路径 → 权限码规则。宿主据此对 SSR 页面做权限守卫，
    /// 不再在宿主代码中硬编码路径。默认空集合（仅贡献端点、页面公开的模块无需声明）。
    /// </summary>
    IEnumerable<PagePermissionRule> PagePermissions => Array.Empty<PagePermissionRule>();
}

/// <summary>页面权限规则：模块声明的页面路径与访问所需权限码。</summary>
/// <param name="Path">页面路径，如 /users（大小写不敏感，比较时忽略尾部斜杠）。</param>
/// <param name="Permission">权限码，如 Identity.Users.Read。</param>
public sealed record PagePermissionRule(string Path, string Permission);
