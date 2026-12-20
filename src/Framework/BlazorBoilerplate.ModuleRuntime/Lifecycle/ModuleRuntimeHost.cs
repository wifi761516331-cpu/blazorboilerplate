using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Caching;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.Abstractions.EventBus;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.Abstractions.Notifications;
using BlazorBoilerplate.Abstractions.Organization;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 模块运行时编排：发现 → 拓扑排序 → ALC 加载 → 生命周期管理。
/// 状态迁移全部经 <see cref="ModuleStateMachine"/> 强约束。
/// </summary>
public sealed class ModuleRuntimeHost
{
    private readonly object _gate = new();
    private readonly ILogger _logger;
    private readonly IConfiguration? _hostConfiguration;
    private readonly IChannelBus? _channelBus;
    private readonly int _drainTimeoutSeconds;

    public ModuleRuntimeHost(ModuleCatalog catalog, ILogger<ModuleRuntimeHost> logger,
        IConfiguration? hostConfiguration = null, IChannelBus? channelBus = null)
    {
        Catalog = catalog;
        _logger = logger;
        _hostConfiguration = hostConfiguration;
        _channelBus = channelBus;
        var configuredDrain = hostConfiguration?.GetValue<int?>($"{ModuleRuntimeOptions.SectionName}:DrainTimeoutSeconds");
        _drainTimeoutSeconds = configuredDrain is > 0 and <= 300 ? configuredDrain.Value : 10;
    }

    public ModuleCatalog Catalog { get; }

    /// <summary>
    /// 宿主根容器（app.Services，进程级生命周期）。由 <c>StartLoadedModulesAsync</c> 在应用构建后设置。
    /// 动态装卸模块时必须用它桥接宿主服务——绝不能用 HTTP 请求 Scope 的 provider，
    /// 否则桥接进去的 Scoped 服务（如 IDispatcher）会绑定一个请求结束即释放的 scope，
    /// 模块容器随后持有僵尸引用，请求时抛 ObjectDisposedException。
    /// </summary>
    public IServiceProvider? RootServices { get; private set; }

    /// <summary>由宿主在 app.Build() 后调用，登记进程级根容器。</summary>
    public void SetRootServices(IServiceProvider root) => RootServices = root;

    private readonly Dictionary<string, LoadedModule> _loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 停靠区（软卸载）：已卸载模块的 ALC/程序集保留，重载时复用 —— 类型身份与启动期 DI 注册一致，
    /// 控制器激活才能解析到模块服务。运行期热加载无法向已构建的宿主容器注册服务（MS.DI 冻结），
    /// 且回收 ALC 会使旧类型身份失效，因此采用软卸载；换版本（替换 DLL）需重启宿主（Smartstore/nop 同语义）。
    /// </summary>
    private readonly Dictionary<string, (ModuleLoadContext Context, Assembly Assembly)> _parked = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, LoadedModule> Loaded => _loaded;

    public sealed class LoadedModule
    {
        public required ModuleDescriptor Descriptor { get; init; }
        public required IModule Instance { get; init; }
        public required Assembly Assembly { get; init; }
        public required ModuleLoadContext LoadContext { get; init; }

        /// <summary>本模块程序集内实现的启动装配点（IModuleStartup），按 Order 升序。</summary>
        public IReadOnlyList<IModuleStartup> Startups { get; init; } = [];

        /// <summary>
        /// 模块级服务提供器（BB 式动态 DI，仅运行期动态加载的模块有值；
        /// 启动期加载的模块服务注册进宿主容器，此属性为 null，控制器走根容器激活）。
        /// </summary>
        public IServiceProvider? Services { get; init; }

        /// <summary>模块级容器里的 IHostedService（动态加载时宿主不会自动启动，由 StartAsync/UnloadAsync 手动管理）。</summary>
        public IReadOnlyList<IHostedService> HostedServices { get; init; } = [];
    }

    /// <summary>启动期批量加载（AutoLoadOnStartup）：单个失败标记 Failed 但不阻断其余（BB 语义）。</summary>
    /// <summary>批量加载全部模块（拓扑序）。启动期传宿主 IServiceCollection；运行期（如首装完成）传 hostServices=null + hostProvider 走 BB 式动态 DI。</summary>
    public void LoadAll(IServiceCollection? hostServices, ApplicationPartManager partManager, IServiceProvider? hostProvider = null)
    {
        var (ordered, errors) = Catalog.ResolveOrder();
        foreach (var error in errors)
            _logger.LogWarning("模块依赖校验：{Error}", error);

        foreach (var descriptor in ordered)
        {
            if (!ShouldLoadModule(descriptor.Manifest.Id))
            {
                _logger.LogInformation("模块 {Id} 被 IncludeModules/ExcludeModules 过滤跳过", descriptor.Manifest.Id);
                continue;
            }
            try
            {
                Load(descriptor, hostServices, partManager, hostProvider);
            }
            catch (Exception ex)
            {
                descriptor.State = ModuleState.Failed;
                descriptor.Error = ex.Message;
                _logger.LogError(ex, "模块 {Id} 加载失败，继续加载其余模块", descriptor.Manifest.Id);
            }
        }
    }

    private bool ShouldLoadModule(string moduleId)
    {
        var opts = _hostConfiguration?.GetSection(ModuleRuntimeOptions.SectionName).Get<ModuleRuntimeOptions>();
        if (opts is null) return true;

        if (opts.IncludeModules is { Length: > 0 } includes &&
            !includes.Any(i => i.Equals(moduleId, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (opts.ExcludeModules is { Length: > 0 } excludes &&
            excludes.Any(e => e.Equals(moduleId, StringComparison.OrdinalIgnoreCase)))
            return false;

        return true;
    }

    /// <summary>
    /// 加载单个模块。启动期传宿主 IServiceCollection（模块服务注册进宿主容器）；
    /// 运行期动态加载传 hostServices=null + hostProvider（宿主容器）——模块服务构建进
    /// <b>模块级 ServiceProvider</b>（BB 式动态 DI：桥接宿主单例白名单），控制器由
    /// <see cref="ModuleControllerActivator"/> 从模块容器激活，全新模块无需重启宿主。
    /// 卸载过的模块经停靠区复用程序集（避免重复加载同版本 DLL）。
    /// </summary>
    public LoadedModule Load(ModuleDescriptor descriptor, IServiceCollection? hostServices, ApplicationPartManager partManager,
        IServiceProvider? hostProvider = null)
    {
        // 运行期动态加载：桥接必须用宿主根容器，不能用调用方传入的 HTTP 请求 Scope。
        // 请求 Scope 会在该次装卸请求结束时释放，桥接进去的 Scoped 服务（IDispatcher 等）
        // 会以单例形式残留在模块容器里成为僵尸引用，后续请求 GetService 抛 ObjectDisposedException。
        hostProvider ??= RootServices;
        lock (_gate)
        {
            if (_loaded.ContainsKey(descriptor.Manifest.Id))
                throw new InvalidOperationException($"模块 {descriptor.Manifest.Id} 已处于加载状态");

            if (descriptor.State is ModuleState.Loading or ModuleState.Running or ModuleState.Unloading)
                throw new InvalidOperationException($"模块 {descriptor.Manifest.Id} 当前状态 {descriptor.State} 不允许加载");

            if (!PlatformContractCompatible(descriptor.Manifest.ContractVersion))
                throw new InvalidOperationException(
                    $"模块 {descriptor.Manifest.Id} 契约版本 {descriptor.Manifest.ContractVersion} 与平台 {PlatformContract.CurrentVersion} 不兼容");

            descriptor.State = ModuleState.Loading;

            // 停靠区复用：重载过的模块直接用保留的 ALC/程序集（类型身份与 DI 注册一致，服务可解析）。
            // 首次加载（启动期或全新安装）才创建 ALC。
            if (!_parked.Remove(descriptor.Manifest.Id, out var parked))
            {
                var entryPath = Path.Combine(descriptor.Directory, descriptor.Manifest.EntryAssembly);
                var alc = new ModuleLoadContext(descriptor.Directory, entryPath);
                // 内存流加载：不锁磁盘 DLL，模块卸载后文件可立即替换（blazorboilerplate 方案）
                var assembly = alc.LoadAssemblyNoLock(entryPath)
                    ?? throw new InvalidOperationException($"入口程序集加载失败：{descriptor.Manifest.EntryAssembly}");
                parked = (alc, assembly);
            }

            var (alcReused, assemblyReused) = parked;
            var entryType = assemblyReused.GetType(descriptor.Manifest.EntryType)
                            ?? throw new InvalidOperationException($"入口类型未找到：{descriptor.Manifest.EntryType}");
            if (!typeof(IModule).IsAssignableFrom(entryType))
                throw new InvalidOperationException($"入口类型 {entryType.FullName} 未实现 IModule");

            var instance = (IModule)Activator.CreateInstance(entryType)!;

            // 先扫描装配点（动态路径的 ConfigureServices 需要遍历它们）
            var startups = ScanStartupInstances(assemblyReused);

            // 启动期：模块服务注册进宿主 IServiceCollection（容器构建后生效）；
            // 运行期动态加载：构建模块级 ServiceProvider（BB 式动态 DI）——
            // 桥接宿主单例白名单（BB ModuleLifecycleManager 同款思路），模块容器随模块卸载而释放。
            IServiceProvider? moduleProvider = null;
            List<IHostedService>? moduleHosted = null;
            if (hostServices is null)
            {
                var moduleServices = new ServiceCollection();
                if (hostProvider is not null)
                    BridgeHostServices(moduleServices, hostProvider);

                var context = new ModuleContext(descriptor.Manifest, descriptor.Directory,
                    (IServiceProvider?)hostProvider ?? EmptyServiceProvider.Instance);
                instance.ConfigureServices(moduleServices, context);
                foreach (var startup in startups)
                    startup.ConfigureServices(moduleServices, _hostConfiguration ?? new ConfigurationBuilder().Build());

                // 确保每个动态模块都有归属自身容器的 Scoped IDispatcher（绝不从宿主根容器桥接单例），
                // 由 ModuleControllerActivator 为每次 HTTP 请求派生的 AsyncServiceScope 隔离生命周期。
                moduleServices.AddCqrs();

                var provider = moduleServices.BuildServiceProvider();
                moduleProvider = provider;
                moduleHosted = [.. provider.GetServices<IHostedService>()];
            }
            else
            {
                var context = new ModuleContext(descriptor.Manifest, descriptor.Directory, EmptyServiceProvider.Instance);
                instance.ConfigureServices(hostServices, context);
            }

            partManager.AddModuleAssembly(assemblyReused);

            var loaded = new LoadedModule
            {
                Descriptor = descriptor,
                Instance = instance,
                Assembly = assemblyReused,
                LoadContext = alcReused,
                Startups = startups,
                Services = moduleProvider,
                HostedServices = moduleHosted ?? []
            };
            _loaded[descriptor.Manifest.Id] = loaded;

            _logger.LogInformation("模块 {Id}@{Version} 已加载（端点已热注册）", descriptor.Manifest.Id, descriptor.Manifest.Version);
            return loaded;
        }
    }

    /// <summary>
    /// 扫描程序集内的 IModuleStartup 实现并实例化（GetTypes 防 ReflectionTypeLoadException），
    /// 单个实例化失败只告警不阻断模块加载（nopCommerce 同款容错）。
    /// </summary>
    private IReadOnlyList<IModuleStartup> ScanStartupInstances(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

        var result = new List<IModuleStartup>();
        foreach (var type in types.Where(t =>
                     typeof(IModuleStartup).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
        {
            try
            {
                if (Activator.CreateInstance(type) is IModuleStartup startup)
                    result.Add(startup);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "模块启动装配点实例化失败：{Type}", type.FullName);
            }
        }
        return result.OrderBy(s => s.Order).ToArray();
    }

    /// <summary>
    /// 扫描全部已发现模块（含未加载）的 IRouteProvider：路由模板是纯字符串，与 ALC 类型身份无关，
    /// 启动期一次注册全部模板后，动态安装/首装的模块控制器经 ApplicationPart 热注册即可命中路由
    /// （首装不重启生效）。程序集经内存流加载（不锁 DLL），仅实例化 RouteProvider（纯配置，无服务依赖）。
    /// </summary>
    public List<IRouteProvider> ScanAllRouteProviders()
    {
        var providers = new List<IRouteProvider>();
        foreach (var descriptor in Catalog.Modules)
        {
            try
            {
                Assembly? assembly;
                lock (_gate)
                {
                    assembly = _loaded.TryGetValue(descriptor.Manifest.Id, out var loaded)
                        ? loaded.Assembly
                        : null;
                }

                if (assembly is null)
                {
                    var entryPath = Path.Combine(descriptor.Directory, descriptor.Manifest.EntryAssembly);
                    var alc = new ModuleLoadContext(descriptor.Directory, entryPath);
                    assembly = alc.LoadAssemblyNoLock(entryPath);
                    if (assembly is null)
                    {
                        alc.Unload();
                        continue;
                    }
                }

                CollectRouteProviders(assembly, providers);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "模块 {Id} 路由扫描失败（端点模板缺失，不影响其它模块）", descriptor.Manifest.Id);
            }
        }
        return providers;
    }

    /// <summary>
    /// 注册全部已发现模块的 <see cref="IRouteProvider"/> 路由：
    /// 已加载模块直接复用其程序集；未加载模块在临时可回收 ALC 中扫描并注册后立即卸载，避免双份 ALC 内存泄漏。
    /// </summary>
    public void RegisterAllModuleRoutes(IEndpointRouteBuilder endpoints)
    {
        var entries = new List<(IRouteProvider Provider, ModuleLoadContext? TempAlc)>();
        try
        {
            foreach (var descriptor in Catalog.Modules)
            {
                ModuleLoadContext? tempAlc = null;
                try
                {
                    Assembly? assembly;
                    lock (_gate)
                    {
                        assembly = _loaded.TryGetValue(descriptor.Manifest.Id, out var loaded)
                            ? loaded.Assembly
                            : null;
                    }

                    if (assembly is null)
                    {
                        var entryPath = Path.Combine(descriptor.Directory, descriptor.Manifest.EntryAssembly);
                        tempAlc = new ModuleLoadContext(descriptor.Directory, entryPath);
                        assembly = tempAlc.LoadAssemblyNoLock(entryPath);
                        if (assembly is null)
                        {
                            tempAlc.Unload();
                            continue;
                        }
                    }

                    var found = new List<IRouteProvider>();
                    CollectRouteProviders(assembly, found);
                    if (found.Count == 0)
                    {
                        tempAlc?.Unload();
                        continue;
                    }

                    for (var i = 0; i < found.Count; i++)
                        entries.Add((found[i], i == 0 ? tempAlc : null));
                }
                catch (Exception ex)
                {
                    tempAlc?.Unload();
                    _logger.LogWarning(ex, "模块 {Id} 路由扫描失败（端点模板缺失，不影响其它模块）", descriptor.Manifest.Id);
                }
            }

            foreach (var item in entries.OrderByDescending(e => e.Provider.Priority))
                item.Provider.RegisterRoutes(endpoints);
        }
        finally
        {
            foreach (var item in entries)
                item.TempAlc?.Unload();
        }
    }

    private void CollectRouteProviders(Assembly assembly, List<IRouteProvider> target)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

        foreach (var type in types.Where(t =>
                     typeof(IRouteProvider).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
        {
            try
            {
                if (Activator.CreateInstance(type) is IRouteProvider provider)
                    target.Add(provider);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "模块路由提供者实例化失败：{Type}", type.FullName);
            }
        }
    }

    /// <summary>
    /// 容器构建前：按 Order 升序执行全部已加载模块的 IModuleStartup.ConfigureServices。
    /// 供宿主在 AddModules 之后、Build 之前调用（与 IModule.ConfigureServices 并存，各自职责见接口注释）。
    /// </summary>
    public void ConfigureModuleServices(IServiceCollection services, IConfiguration configuration)
    {
        foreach (var startup in _loaded.Values.SelectMany(m => m.Startups).OrderBy(s => s.Order))
            startup.ConfigureServices(services, configuration);
    }

    /// <summary>
    /// 桥接宿主单例白名单到模块容器（BB ModuleLifecycleManager 范式）：
    /// 模块控制器的构造依赖（IDispatcher / SetupService / IPermissionCatalog）与日志、配置、
    /// 托管生命周期均来自宿主容器——共享契约在共享程序集，类型身份一致，单例实例全局唯一。
    /// </summary>
    private void BridgeHostServices(IServiceCollection moduleServices, IServiceProvider hostProvider)
    {
        if (_hostConfiguration is not null)
            moduleServices.AddSingleton(_hostConfiguration);
        if (hostProvider.GetService(typeof(ILoggerFactory)) is ILoggerFactory loggerFactory)
            moduleServices.AddSingleton(loggerFactory);
        moduleServices.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        if (hostProvider.GetService(typeof(IHostEnvironment)) is IHostEnvironment hostEnv)
            moduleServices.AddSingleton(hostEnv);
        if (hostProvider.GetService(typeof(TimeProvider)) is TimeProvider timeProvider)
            moduleServices.AddSingleton(timeProvider);
        if (hostProvider.GetService(typeof(ICurrentUser)) is ICurrentUser currentUser)
            moduleServices.AddSingleton(currentUser);
        // 注意：is 模式变量必须显式标注类型——`is { } x` 的编译期类型是 object，
        // AddSingleton(x) 会被推断为 AddSingleton<object>（服务键变成 System.Object，模块解析不到）。
        // 注意：IDispatcher 为 Scoped，绝不从宿主根容器桥接为单例，改由模块自身容器按请求作用域提供。
        if (hostProvider.GetService(typeof(BlazorBoilerplate.Persistence.SetupService)) is BlazorBoilerplate.Persistence.SetupService setup)
            moduleServices.AddSingleton(setup);
        if (hostProvider.GetService(typeof(IPermissionCatalog)) is IPermissionCatalog catalog)
            moduleServices.AddSingleton(catalog);
        // 模块目录：应用中心等模块按 manifest 权限展示可操作模块卡片；单例实例与宿主一致。
        if (hostProvider.GetService(typeof(ModuleCatalog)) is ModuleCatalog moduleCatalog)
            moduleServices.AddSingleton(moduleCatalog);
        // 字符串频道总线（BB ChannelBus 范式）：模块间事件传播的唯一通道，
        // 发布/订阅双方零类型耦合（如模块公告菜单 ↔ Menus 模块订阅同步）
        if (hostProvider.GetService(typeof(Abstractions.IChannelBus)) is Abstractions.IChannelBus channelBus)
            moduleServices.AddSingleton(channelBus);
        if (hostProvider.GetService(typeof(ISettingsService)) is ISettingsService settings)
            moduleServices.AddSingleton(settings);
        // 缓存单例与宿主共享：模块内失效设置/读模型缓存，宿主页与 API 立即可见。
        if (hostProvider.GetService(typeof(ICacheManager)) is ICacheManager cacheManager)
            moduleServices.AddSingleton(cacheManager);
        if (hostProvider.GetService(typeof(IPerRequestCache)) is IPerRequestCache requestCache)
            moduleServices.AddSingleton(requestCache);
        // 组织数据权限上下文：身份模块实现的单例外壳，动态加载的业务模块 DbContext 需要它挂组织过滤。
        if (hostProvider.GetService(typeof(IOrganizationContext)) is IOrganizationContext orgContext)
            moduleServices.AddSingleton(orgContext);
        // 审计侦听器需要当前请求用户；模块级 DbContext 的 IHttpContextAccessor 来自宿主单例。
        if (hostProvider.GetService(typeof(IHttpContextAccessor)) is IHttpContextAccessor accessor)
            moduleServices.AddSingleton(accessor);
        // 平台文件存储：字节读写能力由宿主单例提供，模块只依赖 Abstractions 契约（不携带实现/AWSSDK 私有副本）。
        if (hostProvider.GetService(typeof(IFileStore)) is IFileStore fileStore)
            moduleServices.AddSingleton(fileStore);
        // 平台实时通知：发布门面（模块注入即推送）+ 通道注册表（模块贡献自有通道），均来自宿主根 provider。
        if (hostProvider.GetService(typeof(INotificationNotifier)) is INotificationNotifier notifier)
            moduleServices.AddSingleton(notifier);
        if (hostProvider.GetService(typeof(INotificationChannelRegistry)) is INotificationChannelRegistry channelRegistry)
            moduleServices.AddSingleton(channelRegistry);
        // 平台调度：作业注册表（模块贡献自有定时作业）+ 执行器（超时/重试/防重入），均来自宿主根 provider。
        if (hostProvider.GetService(typeof(ITaskJobRegistry)) is ITaskJobRegistry jobRegistry)
            moduleServices.AddSingleton(jobRegistry);
        if (hostProvider.GetService(typeof(ITaskRunner)) is ITaskRunner taskRunner)
            moduleServices.AddSingleton(taskRunner);
        // 分布式事件总线（CAP + Redis + PostgreSQL，或单机 InMemory）：模块仅依赖 Abstractions 契约。
        if (hostProvider.GetService(typeof(IDistributedEventBus)) is IDistributedEventBus eventBus)
            moduleServices.AddSingleton(eventBus);
        if (hostProvider.GetService(typeof(IDistributedEventRouter)) is IDistributedEventRouter eventRouter)
            moduleServices.AddSingleton(eventRouter);
        // 分布式锁、消费端幂等存储与弹性 HTTP 客户端工厂：模块可直接注入使用。
        if (hostProvider.GetService(typeof(IDistributedLock)) is IDistributedLock distributedLock)
            moduleServices.AddSingleton(distributedLock);
        if (hostProvider.GetService(typeof(IDistributedIdempotencyStore)) is IDistributedIdempotencyStore idempotencyStore)
            moduleServices.AddSingleton(idempotencyStore);
        if (hostProvider.GetService(typeof(IHttpClientFactory)) is IHttpClientFactory httpClientFactory)
            moduleServices.AddSingleton(httpClientFactory);
        if (hostProvider.GetService(typeof(IHostApplicationLifetime)) is IHostApplicationLifetime hostLifetime)
            moduleServices.AddSingleton(hostLifetime);
    }

    /// <summary>查模块程序集对应的模块级服务提供器（模块控制器激活用；启动期模块返回 null，走根容器）。</summary>
    public IServiceProvider? TryGetModuleServices(Assembly controllerAssembly)
    {
        lock (_gate)
        {
            return _loaded.Values.FirstOrDefault(m => m.Assembly == controllerAssembly && m.Services is not null)?.Services;
        }
    }

    /// <summary>
    /// 管道构建阶段：按 Order 升序执行全部已加载模块的 IModuleStartup.Configure。
    /// 供宿主在 UseAuthentication 之后、终结点映射前后调用（用 StartupOrders 常量对齐插入点）。
    /// </summary>
    public void ConfigureModulePipeline(IApplicationBuilder app)
    {
        foreach (var startup in _loaded.Values.SelectMany(m => m.Startups).OrderBy(s => s.Order))
            startup.Configure(app);
    }

    /// <summary>动态加载后立即启动（StartAsync）：模块生命周期 + 模块容器里的 IHostedService（宿主不会自动启动它们）。</summary>
    public async Task StartAsync(LoadedModule loaded, CancellationToken ct = default)
    {
        loaded.Descriptor.Error = null;
        await loaded.Instance.StartAsync(ct);
        foreach (var hosted in loaded.HostedServices)
            await hosted.StartAsync(ct);
        loaded.Descriptor.State = ModuleState.Running;
        _logger.LogInformation("模块 {Id} 已启动", loaded.Descriptor.Manifest.Id);

        // 统一发布模块本地化词典（与 sf:menus/upsert/{id} 完全对称的频道总线范式）
        await PublishModuleLocalizationUpsertAsync(loaded, ct);
    }

    private async Task PublishModuleLocalizationUpsertAsync(LoadedModule loaded, CancellationToken ct)
    {
        if (_channelBus is null) return;
        var locDir = Path.Combine(loaded.Descriptor.Directory, "localization");
        if (!Directory.Exists(locDir)) return;

        var bundles = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var jsonFile in Directory.EnumerateFiles(locDir, "*.json"))
        {
            var culture = Path.GetFileNameWithoutExtension(jsonFile);
            try
            {
                var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
                    await File.ReadAllTextAsync(jsonFile, System.Text.Encoding.UTF8, ct));
                if (dict is { Count: > 0 })
                    bundles[culture] = dict;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取模块 {Id} 多语言文件 {File} 失败", loaded.Descriptor.Manifest.Id, jsonFile);
            }
        }

        if (bundles.Count == 0) return;

        try
        {
            var payload = System.Text.Json.JsonSerializer.Serialize(bundles);
            await _channelBus.PublishAsync($"sf:localization/upsert/{loaded.Descriptor.Manifest.Id}", payload, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "模块 {Id} 多语言公告发布失败", loaded.Descriptor.Manifest.Id);
        }
    }

    /// <summary>
    /// 卸载模块：StopAccepting → Drain → Stop → DisposeAsync → 移除 ApplicationPart → ALC Unload。
    /// 状态回到 Installed（保留已安装包，可再次加载——BB 语义）。
    /// </summary>
    public async Task<bool> UnloadAsync(string id, ApplicationPartManager partManager, CancellationToken ct = default)
    {
        LoadedModule? loaded;
        lock (_gate)
        {
            if (!_loaded.TryGetValue(id, out loaded))
                return false;

            if (loaded.Descriptor.Manifest.IsEssential)
                throw new InvalidOperationException($"模块 {id} 为必要模块（isEssential），不可卸载");

            if (!ModuleStateMachine.CanMove(loaded.Descriptor.State, ModuleState.Unloading))
                throw new InvalidOperationException($"模块 {id} 当前状态 {loaded.Descriptor.State} 不允许卸载");

            loaded.Descriptor.State = ModuleState.Unloading;
            _loaded.Remove(id);
        }

        try
        {
            await loaded.Instance.StopAcceptingAsync(ct);
            using (var drainCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                drainCts.CancelAfter(TimeSpan.FromSeconds(_drainTimeoutSeconds));
                await loaded.Instance.DrainAsync(drainCts.Token);
            }
            await loaded.Instance.StopAsync(ct);
            await loaded.Instance.DisposeAsync();

            // 模块容器里的托管服务（动态加载时宿主不会自动启停）：逆序停止
            foreach (var hosted in loaded.HostedServices.Reverse())
                await hosted.StopAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "模块 {Id} 停机阶段异常", id);
        }

        partManager.RemoveModuleAssembly(loaded.Assembly);

        // 摘除该模块在事件总线上的全部订阅，防止卸载后闭包残留或钉住程序集
        _channelBus?.UnsubscribeModule(id);

        // 摘除该模块贡献的全部投递通道（用宿主根 provider，避免旧 ALC 被注册表单例钉住）
        if (RootServices?.GetService(typeof(INotificationChannelRegistry)) is INotificationChannelRegistry channelRegistry)
        {
            try { channelRegistry.UnregisterModule(id); }
            catch (Exception ex) { _logger.LogWarning(ex, "模块 {Id} 摘除投递通道失败", id); }
        }

        // 摘除该模块贡献的全部定时作业（用宿主根 provider，避免旧 ALC 被注册表单例钉住）
        if (RootServices?.GetService(typeof(ITaskJobRegistry)) is ITaskJobRegistry jobRegistry)
        {
            try { jobRegistry.UnregisterModule(id); }
            catch (Exception ex) { _logger.LogWarning(ex, "模块 {Id} 摘除定时作业失败", id); }
        }

        // 统一发布菜单移除与多语言移除事件（同步等待订阅模块清理后再返回）
        if (_channelBus is not null)
        {
            try
            {
                await _channelBus.PublishAsync($"sf:menus/remove/{id}", "", ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "模块 {Id} 菜单移除事件发布失败", id);
            }

            try
            {
                await _channelBus.PublishAsync($"sf:localization/remove/{id}", "", ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "模块 {Id} 多语言移除事件发布失败", id);
            }
        }

        // 模块级容器随模块释放（BB 式动态 DI 的生命周期终点，优先异步释放）
        if (loaded.Services is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();
        else
            (loaded.Services as IDisposable)?.Dispose();

        // 软卸载：ALC/程序集进停靠区而非 Unload —— 重载时复用（避免重复加载同版本 DLL），
        // 换版本（替换模块 DLL）需重启宿主生效（Smartstore 插件升级同语义）。
        lock (_gate)
        {
            _parked[loaded.Descriptor.Manifest.Id] = (loaded.LoadContext, loaded.Assembly);
        }

        loaded.Descriptor.State = ModuleState.Installed;
        _logger.LogInformation("模块 {Id} 已卸载（模块容器已释放，程序集保留在停靠区；换版本需重启宿主）", id);
        return true;
    }

    /// <summary>宿主停机时优雅停止并排空所有已加载模块（逆序执行，含必要模块）。</summary>
    public async Task StopAllAsync(CancellationToken ct = default)
    {
        List<LoadedModule> snapshot;
        lock (_gate)
        {
            snapshot = _loaded.Values.Reverse().ToList();
        }

        foreach (var loaded in snapshot)
        {
            try
            {
                await loaded.Instance.StopAcceptingAsync(ct);
                using var drainCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                drainCts.CancelAfter(TimeSpan.FromSeconds(_drainTimeoutSeconds));
                await loaded.Instance.DrainAsync(drainCts.Token);
                await loaded.Instance.StopAsync(ct);
                await loaded.Instance.DisposeAsync();

                foreach (var hosted in loaded.HostedServices.Reverse())
                    await hosted.StopAsync(ct);

                if (loaded.Services is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync();
                else
                    (loaded.Services as IDisposable)?.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "宿主停机阶段停止模块 {Id} 异常", loaded.Descriptor.Manifest.Id);
            }
        }
    }

    private static bool PlatformContractCompatible(string moduleContract)
        => moduleContract == PlatformContract.CurrentVersion;

    /// <summary>B1 占位：模块 Configure 阶段暂不提供宿主服务（B2 引入模块级服务提供器）。</summary>
    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public static readonly EmptyServiceProvider Instance = new();
        public object? GetService(Type serviceType) => null;
    }

    private sealed class ModuleContext(ModuleManifest manifest, string directory, IServiceProvider hostServices) : IModuleContext
    {
        public ModuleManifest Manifest { get; } = manifest;
        public string ModuleDirectory { get; } = directory;
        public IServiceProvider HostServices { get; } = hostServices;
    }
}
