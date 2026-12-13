using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.ModuleRuntime.Caching;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>宿主接入扩展。</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册模块运行时：发现模块 → 按拓扑序批量加载（ConfigureServices + ApplicationPart）。
    /// autoLoad 覆盖配置项（宿主可用其实现"未安装不加载模块"）。
    /// 模块 StartAsync 由宿主在应用构建完成后调用 <see cref="StartLoadedModulesAsync"/> 触发。
    /// </summary>
    public static ModuleRuntimeHost AddSmartModules(
        this IServiceCollection services,
        IConfiguration configuration,
        ApplicationPartManager partManager,
        bool? autoLoad = null)
    {
        var options = configuration.GetSection(ModuleRuntimeOptions.SectionName).Get<ModuleRuntimeOptions>()
                      ?? new ModuleRuntimeOptions();
        var shouldAutoLoad = autoLoad ?? options.AutoLoadOnStartup;

        // 进程级缓存 + 请求级缓存：模块容器经宿主桥接使用同一实例。
        services.AddSmartCaching(configuration);

        var root = ResolvePackagesRoot(options.PackagesRoot);
        var catalog = ModuleCatalog.Discover(root, msg => Console.WriteLine($"[ModuleRuntime] {msg}"));

        var loggerFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Information));

        // 进程内字符串频道总线（BB ChannelBus 范式）：模块间事件传播的唯一通道，
        // 消息是字符串 JSON，发布/订阅双方零类型耦合（如模块公告菜单 ↔ Menus 模块订阅同步）
        var channelBus = new InMemoryChannelBus(loggerFactory.CreateLogger<InMemoryChannelBus>());
        var runtime = new ModuleRuntimeHost(catalog, loggerFactory.CreateLogger<ModuleRuntimeHost>(), configuration, channelBus);

        services.AddSingleton<IChannelBus>(channelBus);

        // 审计侦听器经 IHttpContextAccessor 取当前用户（AuditSaveChangesInterceptor）
        services.AddHttpContextAccessor();

        services.AddOptions<ModuleRuntimeOptions>()
            .Bind(configuration.GetSection(ModuleRuntimeOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.PackagesRoot), "ModuleRuntime:PackagesRoot 不能为空")
            .Validate(o => o.DrainTimeoutSeconds is > 0 and <= 300, "ModuleRuntime:DrainTimeoutSeconds 必须在 1..300 之间")
            .ValidateOnStart();
        services.AddSingleton(runtime);
        services.AddSingleton(catalog);
        services.AddSingleton<ModuleAuditLog>();
        // 必须按接口注册：MVC 通过 IEnumerable<IActionDescriptorChangeProvider> 枚举变更源
        services.AddSingleton<Microsoft.AspNetCore.Mvc.Infrastructure.IActionDescriptorChangeProvider>(ModuleActionDescriptorChangeProvider.Instance);
        // BB 式动态 DI 的 MVC 接入点：动态加载模块的控制器从模块级 ServiceProvider 激活
        services.Replace(ServiceDescriptor.Singleton<Microsoft.AspNetCore.Mvc.Controllers.IControllerActivator, ModuleControllerActivator>());

        if (shouldAutoLoad)
            runtime.LoadAll(services, partManager);

        return runtime;
    }

    /// <summary>应用构建完成后调用：记住宿主根容器并启动所有已加载模块。</summary>
    public static async Task StartLoadedModulesAsync(this ModuleRuntimeHost runtime, IServiceProvider? hostServices = null)
    {
        // app.Services 是根 provider（进程级生命周期），供运行期动态装卸模块桥接宿主服务使用。
        // 绝不能拿 HTTP 请求 Scope 的 provider 覆盖它（Scoped 服务会绑定短命 scope 变僵尸引用）。
        if (hostServices is not null && runtime.RootServices is null)
            runtime.SetRootServices(hostServices);

        foreach (var loaded in runtime.Loaded.Values)
        {
            if (loaded.Descriptor.State != ModuleState.Loading)
                continue;
            try
            {
                await runtime.StartAsync(loaded);
            }
            catch (Exception ex)
            {
                loaded.Descriptor.State = ModuleState.Failed;
                loaded.Descriptor.Error = ex.Message;
                Console.WriteLine($"[ModuleRuntime] 模块 {loaded.Descriptor.Manifest.Id} 启动失败：{ex.Message}");
            }
        }
    }

    /// <summary>解析模块根目录：绝对路径直用；相对路径从当前目录向上查找（最多 5 级）。</summary>
    private static string ResolvePackagesRoot(string packagesRoot)
    {
        if (Path.IsPathRooted(packagesRoot))
            return packagesRoot;

        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, packagesRoot);
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), packagesRoot);
    }
}
