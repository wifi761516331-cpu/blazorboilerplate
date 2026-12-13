using BlazorBoilerplate.Core;

namespace Platform.Menus.Domain;

/// <summary>菜单管理模块权限点目录（模块自治声明，宿主 IPermissionCatalog 汇总生效）。</summary>
public static class MenusPermissions
{
    public static readonly (string Key, string Name)[] All =
    [
        ("Menus.Read", "查看菜单"),
        ("Menus.Manage", "管理菜单（创建 / 编辑 / 删除 / 菜单项树维护）"),
    ];
}

/// <summary>菜单项链接类型：应用内路由、外部 URL、分组标题或按钮权限。</summary>
public enum MenuItemLinkType
{
    /// <summary>应用内路由路径（以 / 开头）。</summary>
    Route = 0,
    /// <summary>外部 URL（http/https）。</summary>
    Url = 1,
    /// <summary>分组标题（无链接；渲染端作为分组头，子项挂其下）。</summary>
    Header = 2,
    /// <summary>按钮 / 操作权限节点（无链接；挂在菜单项下表达 RBAC 按钮权限，侧边栏不渲染）。</summary>
    Button = 3,
}
