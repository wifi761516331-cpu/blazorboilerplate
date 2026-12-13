using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.ModuleRuntime;

namespace BlazorBoilerplate.Host.Api.Auth;

/// <summary>
/// 权限目录实现：汇总当前已加载模块的 manifest.permissions（声明式权限点：键 + 显示名）。
/// 与模块装卸实时同步（每次读取都从 runtime.Loaded 重新聚合，按模块 displayOrder 排序，
/// 分组取模块显示名）；宿主核心页权限（模块装卸等）以 core 伪模块常量追加。
/// 身份模块签发管理员全权限、权限矩阵渲染都注入本契约即可，模块自治无需改身份模块代码。
/// </summary>
public sealed class ModulePermissionCatalog(ModuleRuntimeHost runtime) : IPermissionCatalog
{
    /// <summary>宿主核心页权限（宿主不是模块、manifest 无处声明，在此以常量追加）。</summary>
    private static readonly PermissionDescriptor[] CoreDescriptors =
    [
        new("Modules.Manage", "模块装卸", "平台管理"),
    ];

    public IReadOnlyList<PermissionDescriptor> Descriptors =>
    [
        .. runtime.Loaded.Values
            .OrderBy(m => m.Descriptor.Manifest.DisplayOrder)
            .SelectMany(m => m.Descriptor.Manifest.Permissions.Select(p =>
                new PermissionDescriptor(p.Key, p.Name, m.Descriptor.Manifest.DisplayName))),
        .. CoreDescriptors,
    ];

    public IReadOnlyCollection<string> AllKeys =>
        Descriptors.Select(d => d.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
