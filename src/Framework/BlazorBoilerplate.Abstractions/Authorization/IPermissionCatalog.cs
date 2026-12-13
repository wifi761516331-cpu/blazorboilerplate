namespace BlazorBoilerplate.Abstractions;

/// <summary>权限点描述符（权限矩阵渲染单元：码 + 显示名 + 分组）。</summary>
public sealed record PermissionDescriptor(string Key, string Name, string Group);

/// <summary>
/// 权限目录：宿主汇总全部已加载模块 manifest 声明的权限点（声明式，模块自治）。
/// 身份模块签发管理员全权限、权限矩阵展示都读这份目录，新增模块权限无需改动身份模块代码。
/// 契约放 Abstractions（共享白名单），保证宿主实现与模块注入的类型身份单一。
/// </summary>
public interface IPermissionCatalog
{
    /// <summary>全部权限描述符（按模块 displayOrder 排序，分组 = 模块显示名）。</summary>
    IReadOnlyList<PermissionDescriptor> Descriptors { get; }

    /// <summary>全部权限码（大小写去重）。</summary>
    IReadOnlyCollection<string> AllKeys { get; }
}
