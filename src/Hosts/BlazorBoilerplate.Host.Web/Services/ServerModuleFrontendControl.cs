using System.Reflection;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// Server 端模块前端控制器：桥接 Host.Web 的 ModuleFrontendRegistry / ModuleFrontendLoader /
/// DynamicPagePermissions / UiSlotRegistry，与 WASM 端的 ClientModuleCatalog 共享同一套 IModuleFrontendControl 契约。
/// </summary>
public sealed class ServerModuleFrontendControl(
    ModuleFrontendRegistry registry,
    ModuleFrontendLoader loader,
    DynamicPagePermissions pagePermissions,
    UiSlotRegistry slotRegistry) : IModuleFrontendControl
{
    public IReadOnlyList<Assembly> Assemblies => registry.Assemblies;

    public int Version => registry.Version;

    public event Action? Changed
    {
        add => registry.Changed += value;
        remove => registry.Changed -= value;
    }

    public Task<bool> LoadOneAsync(string moduleId, CancellationToken ct = default)
        => Task.FromResult(loader.LoadOne(moduleId));

    public Task<bool> UnloadOneAsync(string moduleId, CancellationToken ct = default)
        => Task.FromResult(loader.UnloadOne(moduleId));

    public bool TryGetPagePermission(string path, out string permission)
        => pagePermissions.TryGet(path, out permission);

    public IReadOnlyList<Type> GetSlotComponents(string slotName)
        => slotRegistry.Get(slotName);

    public IReadOnlyList<BlazorBoilerplate.Abstractions.UiSlotEntry> GetSlotEntries(string slotName)
        => slotRegistry.GetEntries(slotName);

    public IReadOnlyList<BlazorBoilerplate.Abstractions.UiSlotEntry> GetAllSlotEntries()
        => slotRegistry.GetAllEntries();
}
