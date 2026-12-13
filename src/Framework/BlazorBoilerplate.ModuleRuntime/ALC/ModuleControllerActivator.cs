using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 模块感知的控制器激活器（BB 式动态 DI 的 MVC 接入点）：
/// 控制器属于<b>运行期动态加载</b>的模块（LoadedModule.Services 非 null）时，
/// 从该模块自己的 ServiceProvider 构造（桥接宿主单例 + 模块私有服务，无需重启宿主）；
/// 其余控制器（宿主 / 启动期模块）保持默认语义——从请求根容器激活。
/// </summary>
public sealed class ModuleControllerActivator(ModuleRuntimeHost runtime) : IControllerActivator
{
    public object Create(ControllerContext context)
    {
        var controllerType = context.ActionDescriptor.ControllerTypeInfo.AsType();
        var moduleServices = runtime.TryGetModuleServices(controllerType.Assembly);
        var services = moduleServices ?? context.HttpContext.RequestServices;
        return ActivatorUtilities.CreateInstance(services, controllerType);
    }

    public void Release(ControllerContext context, object controller)
    {
        (controller as IDisposable)?.Dispose();
    }
}
