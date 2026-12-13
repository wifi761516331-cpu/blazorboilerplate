using System.Reflection;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>
/// 双端（Server / WASM）统一的模块前端控制契约：
/// - Server 模式由 Host.Web 的 ServerModuleFrontendControl 实现（直连 ModuleFrontendLoader + Registry + UiSlotRegistry）；
/// - WASM 模式由 Host.Web.Client 的 ClientModuleCatalog 实现（通过 /_modules/client/* 拉取清单与 DLL 并动态载入）。
/// </summary>
public interface IModuleFrontendControl
{
    /// <summary>当前已加载的模块前端程序集（供 Router.AdditionalAssemblies 使用）。</summary>
    IReadOnlyList<Assembly> Assemblies { get; }

    /// <summary>版本号（变更时递增，驱动 Router @key 重建路由表）。</summary>
    int Version { get; }

    /// <summary>程序集变更事件（模块热装卸后触发，通知 Router 与侧边栏自动刷新）。</summary>
    event Action? Changed;

    /// <summary>模块热加载后同步前端程序集。</summary>
    Task<bool> LoadOneAsync(string moduleId, CancellationToken ct = default);

    /// <summary>模块热卸载后同步下线前端程序集。</summary>
    Task<bool> UnloadOneAsync(string moduleId, CancellationToken ct = default);

    /// <summary>查询页面路径所需权限码（供客户端导航守卫使用）。</summary>
    bool TryGetPagePermission(string path, out string permission);

    /// <summary>获取指定页面插槽（Widget Zone）注册的组件类型列表（向后兼容）。</summary>
    IReadOnlyList<Type> GetSlotComponents(string slotName);

    /// <summary>获取指定页面插槽注册的完整部件描述列表。</summary>
    IReadOnlyList<BlazorBoilerplate.Abstractions.UiSlotEntry> GetSlotEntries(string slotName);

    /// <summary>获取全部已注册插槽部件（供插槽部件管理视图使用）。</summary>
    IReadOnlyList<BlazorBoilerplate.Abstractions.UiSlotEntry> GetAllSlotEntries();
}

