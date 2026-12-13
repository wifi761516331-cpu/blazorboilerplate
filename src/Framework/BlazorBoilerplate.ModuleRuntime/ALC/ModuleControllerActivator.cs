using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 模块感知的控制器激活器（BB 式动态 DI 的 MVC 接入点）：
/// 控制器属于<b>运行期动态加载</b>的模块（LoadedModule.Services 非 null）时，
/// 为每次 HTTP 请求从模块根容器派生独立 <see cref="AsyncServiceScope"/> 并随请求结束自动释放
/// （确保 Scoped <c>DbContext</c> / <c>IDispatcher</c> 严格请求隔离，避免并发冲突与连接泄漏）；
/// 其余控制器（宿主 / 启动期模块）保持默认语义——从请求根容器激活。
/// </summary>
public sealed class ModuleControllerActivator(ModuleRuntimeHost runtime) : IControllerActivator
{
    public object Create(ControllerContext context)
    {
        var controllerType = context.ActionDescriptor.ControllerTypeInfo.AsType();
        var moduleServices = runtime.TryGetModuleServices(controllerType.Assembly);
        if (moduleServices is null)
            return ActivatorUtilities.CreateInstance(context.HttpContext.RequestServices, controllerType);

        var scope = moduleServices.CreateAsyncScope();
        context.HttpContext.Response.RegisterForDisposeAsync(scope);
        return ActivatorUtilities.CreateInstance(scope.ServiceProvider, controllerType);
    }

    public void Release(ControllerContext context, object controller)
    {
        (controller as IDisposable)?.Dispose();
    }
}
