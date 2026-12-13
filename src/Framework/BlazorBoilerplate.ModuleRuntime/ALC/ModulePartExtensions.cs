using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 模块装卸时通知 MVC 重建 ActionDescriptor（控制器端点热刷新，不重启宿主）。
/// </summary>
public sealed class ModuleActionDescriptorChangeProvider : IActionDescriptorChangeProvider
{
    public static ModuleActionDescriptorChangeProvider Instance { get; } = new();

    private CancellationTokenSource _cts = new();

    public IChangeToken GetChangeToken() => new CancellationChangeToken(_cts.Token);

    public void Signal()
    {
        var old = Interlocked.Exchange(ref _cts, new CancellationTokenSource());
        old.Cancel();
    }
}

/// <summary>模块卸载后的静态文件提供器通知（B4 用于前端资源刷新，占位）。</summary>
public sealed class ModuleFileProviderChangeToken : IChangeToken
{
    public bool HasChanged => false;
    public bool ActiveChangeCallbacks => false;
    public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => EmptyDisposable.Instance;

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }
}

/// <summary>模块程序集 ApplicationPart（B4 前端 RCL 静态资源沿用此模式）。</summary>
public static class ModulePartExtensions
{
    public static void AddModuleAssembly(this ApplicationPartManager partManager, Assembly assembly)
    {
        if (partManager.ApplicationParts.Any(p => p is AssemblyPart ap && ap.Assembly == assembly))
            return;
        partManager.ApplicationParts.Add(new AssemblyPart(assembly));
        ModuleActionDescriptorChangeProvider.Instance.Signal();
    }

    public static bool RemoveModuleAssembly(this ApplicationPartManager partManager, Assembly assembly)
    {
        var part = partManager.ApplicationParts.FirstOrDefault(p => p is AssemblyPart ap && ap.Assembly == assembly);
        if (part is null)
            return false;
        partManager.ApplicationParts.Remove(part);
        ModuleActionDescriptorChangeProvider.Instance.Signal();
        return true;
    }
}
