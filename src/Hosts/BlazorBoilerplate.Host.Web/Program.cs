using System.Net;
using System.Reflection;
using System.Security.Claims;
using AntDesign.ProLayout;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Modules;
using BlazorBoilerplate.Clustering;
using BlazorBoilerplate.FileStorage;
using BlazorBoilerplate.Host.Web.Auth;
using BlazorBoilerplate.Host.Web.Client;
using BlazorBoilerplate.Host.Web.Client.Services;
using BlazorBoilerplate.Host.Web.Components;
using BlazorBoilerplate.Host.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// 前置反向代理场景：仅在显式配置可信代理时启用转发头解析，避免内网客户端伪造 X-Forwarded-For
var trustedProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var trustedNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
if (trustedProxies.Length > 0 || trustedNetworks.Length > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        foreach (var cidr in trustedNetworks)
        {
            var parts = cidr.Split('/');
            if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var address) && int.TryParse(parts[1], out var prefix))
                options.KnownIPNetworks.Add(new System.Net.IPNetwork(address, prefix));
        }
        foreach (var proxy in trustedProxies)
        {
            if (IPAddress.TryParse(proxy, out var address))
                options.KnownProxies.Add(address);
        }
    });
}

// 显式加载静态 Web 资源清单（确保 _framework/*.wasm、_content/AntDesign 等在任意启动方式下都可命中）
builder.WebHost.UseStaticWebAssets();

// Blazor Web App：同时启用 Interactive Server + Interactive WebAssembly（支持 Server / WebAssembly / Auto 三模式）
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

// Ant Design Blazor 组件库与 ProLayout 配置（全站 UI 单一来源；模块 RCL 经 ALC 共享宿主副本）
builder.Services.AddAntDesign();
builder.Services.Configure<ProSettings>(builder.Configuration.GetSection("ProSettings"));

// 集群基础设施：配置了 Redis 时持久化 DataProtection 密钥并启用集群级模块热同步（单机零开销）
builder.Services.AddFileStorage(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddClustering(builder.Configuration);
builder.Services.AddHostedService<ClusterWebModuleSyncHostedService>();

// 分布式链路追踪与指标：OpenTelemetry + OTLP 导出（与 bb-api 串联成完整跨服务调用链）
builder.Services.AddObservability(builder.Configuration, defaultServiceName: "bb-web");

// K8s 存活/就绪健康探针（/health/live，已被 OpenTelemetry 过滤器排除，避免探针刷屏链路追踪）
builder.Services.AddHealthChecks();

// 认证：浏览器 ↔ Web 宿主 Cookie 票据（内含 API access token）
builder.Services.AddWebHostAuth();
builder.Services.AddScoped<BearerHandler>();
builder.Services.AddTransient<ClientIpForwardingHandler>();

// 运维面板同源反向代理（YARP）：Headlamp / CAP / Aspire 经主站转发，各自带权限校验
builder.Services.AddOpsConsoleProxy(builder.Configuration);

var apiBaseUrl = builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5100";

// Server 端直连 Host.Api 的类型化与命名客户端（BearerHandler 自动附加 Authorization + 弹性治理）
builder.Services.AddHttpClient<ModulesApiClient>(c =>
{
    c.BaseAddress = new Uri(apiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(120);
}).AddHttpMessageHandler<ClientIpForwardingHandler>()
  .AddHttpMessageHandler<BearerHandler>()
  .AddPlatformResilience(builder.Configuration, disableRetryForUnsafeMethods: true, totalTimeoutOverride: TimeSpan.FromSeconds(120));

builder.Services.AddHttpClient<SetupApiClient>(c =>
{
    c.BaseAddress = new Uri(apiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(120);
}).AddHttpMessageHandler<ClientIpForwardingHandler>()
  .AddPlatformResilience(builder.Configuration, disableRetryForUnsafeMethods: true, totalTimeoutOverride: TimeSpan.FromSeconds(120));

builder.Services.AddHttpClient("api", c =>
{
    c.BaseAddress = new Uri(apiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(30);
}).AddHttpMessageHandler<ClientIpForwardingHandler>()
  .AddHttpMessageHandler<BearerHandler>()
  .AddPlatformResilience(builder.Configuration);

// WASM 同源 BFF 反向代理与认证专用 HttpClient（不挂 BearerHandler，避免刷新链路递归；对非幂等 POST 禁重试）
builder.Services.AddHttpClient("bff-proxy", c =>
{
    c.Timeout = TimeSpan.FromSeconds(120);
}).AddHttpMessageHandler<ClientIpForwardingHandler>()
  .AddPlatformResilience(builder.Configuration, disableRetryForUnsafeMethods: true, totalTimeoutOverride: TimeSpan.FromSeconds(120));
builder.Services.AddHttpClient("bff-auth", c =>
{
    c.BaseAddress = new Uri(apiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(15);
}).AddHttpMessageHandler<ClientIpForwardingHandler>()
  .AddPlatformResilience(builder.Configuration);

// 模块前端动态路由：启动期扫描 modules/installed 加载 RCL；运行期装卸经 ModuleFrontendLoader 同步
builder.Services.AddSingleton<ModuleFrontendRegistry>();
builder.Services.AddSingleton<UiSlotRegistry>();
builder.Services.AddSingleton<DynamicPagePermissions>();
builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILogger<ModuleFrontendLoader>>();
    // 模块安装根目录：绝对路径直用（容器部署）；相对路径自内容根向上查找（本地源码树布局）
    var modulesRoot = ModulePathResolver.Resolve(
        builder.Configuration["ModuleRuntime:PackagesRoot"],
        builder.Environment.ContentRootPath,
        Directory.GetCurrentDirectory());
    var loader = new ModuleFrontendLoader(
        Path.GetFullPath(modulesRoot),
        sp.GetRequiredService<ModuleFrontendRegistry>(),
        sp.GetRequiredService<UiSlotRegistry>(),
        sp.GetRequiredService<DynamicPagePermissions>(),
        logger);
    loader.LoadAll(loader.ModulesRoot);
    return loader;
});
// Server 端 IModuleFrontendControl 适配器（与 WASM 端 ClientModuleCatalog 共享同一接口）
builder.Services.AddSingleton<IModuleFrontendControl, ServerModuleFrontendControl>();
builder.Services.AddScoped<ClientLocalizationService>();
builder.Services.AddScoped<ILocalizationService>(sp =>
    sp.GetRequiredService<ClientLocalizationService>());
builder.Services.AddScoped<ISiteSettingsService, ClientSiteSettingsService>();
builder.Services.AddScoped<ISlotWidgetStateService, ClientSlotWidgetStateService>();
builder.Services.AddScoped<UserThemePreferenceService>();
builder.Services.AddScoped<AccountStateService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}

// 强制解析加载器：触发模块前端 RCL 的启动期扫描加载（先于首帧渲染），并注册宿主核心内置部件
_ = app.Services.GetRequiredService<ModuleFrontendLoader>();
app.Services.GetRequiredService<UiSlotRegistry>().RegisterFromAssembly(typeof(ClientRoutes).Assembly, "core");

var moduleFrontends = app.Services.GetRequiredService<ModuleFrontendRegistry>().Assemblies;

// 扫描宿主 + 模块前端程序集里的 IRouteProvider
var routeProviders = new List<IRouteProvider>();
var providerAssemblies = new[] { typeof(Program).Assembly }.Concat(moduleFrontends);
foreach (var asm in providerAssemblies)
{
    Type[] types;
    try { types = asm.GetTypes(); }
    catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }
    foreach (var type in types.Where(t =>
                 typeof(IRouteProvider).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
    {
        try
        {
            if (Activator.CreateInstance(type) is IRouteProvider provider)
                routeProviders.Add(provider);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "模块路由提供者实例化失败：{Type}", type.FullName);
        }
    }
}

var pagePermissions = app.Services.GetRequiredService<DynamicPagePermissions>();
foreach (var rule in routeProviders.SelectMany(p => p.PagePermissions))
    pagePermissions.AddRules(typeof(Program).Assembly.GetName().Name!, [rule]);

foreach (var provider in routeProviders.OrderByDescending(p => p.Priority))
    provider.RegisterRoutes(app);

if (trustedProxies.Length > 0 || trustedNetworks.Length > 0)
    app.UseForwardedHeaders();

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// 未登录访问后台页跳登录页（首装向导 / 登录 / BFF 端点 / WASM 框架与模块资源 / 静态资源除外）
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    var endpoint = context.GetEndpoint();
    var isPublic = endpoint?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null
        || path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/setup", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/_", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/fonts/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)
        // 运维面板同源代理：认证与权限由 YARP 路由的 AuthorizationPolicy 全权处理，
        // 这里放行以免本中间件先把未登录请求重定向到 /login（iframe 内会错乱）
        || path.StartsWith("/headlamp/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/cap/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/aspire/", StringComparison.OrdinalIgnoreCase);

    var refresher = context.RequestServices.GetRequiredService<BffTokenRefreshService>();

    // 会话失效回跳（/login?expired=1）：立即清除失效 Cookie 与刷新缓存，阻断 / ↔ /login 死循环
    if (path.Equals("/login", StringComparison.OrdinalIgnoreCase) &&
        context.Request.Query.ContainsKey("expired"))
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            refresher.ClearUser(context.User.FindFirst(ClaimTypes.Email)?.Value);
            await context.SignOutAsync(WebAuth.CookieScheme);
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
        }
        await next();
        return;
    }

    // 旧版 Cookie（缺少 sf_refresh）直接作废登出，避免升级双令牌后出现 / ↔ /login 死循环
    if (context.User.Identity?.IsAuthenticated == true &&
        string.IsNullOrWhiteSpace(context.User.FindFirst(WebAuth.RefreshClaim)?.Value))
    {
        await context.SignOutAsync(WebAuth.CookieScheme);
        if (!isPublic)
        {
            context.Response.Redirect("/login");
            return;
        }
    }

    // 整页刷新（F5）进入受保护页时：若 AccessToken 已临近/超过过期时间，先在 HTTP 阶段静默刷新；
    // 若刷新失败（如数据库重置、会话被吊销、账号被禁用），直接清 Cookie 跳登录页，避免首屏闪动
    if (!isPublic && context.User.Identity?.IsAuthenticated == true)
    {
        var email = context.User.FindFirst(ClaimTypes.Email)?.Value;
        var access = context.User.FindFirst(WebAuth.AccessClaim)?.Value;
        var refresh = context.User.FindFirst(WebAuth.RefreshClaim)?.Value;
        long.TryParse(context.User.FindFirst(WebAuth.ExpiresAtClaim)?.Value, out var exp);

        if (!string.IsNullOrWhiteSpace(refresh) &&
            BffTokenRefreshService.NeedsRefresh(access, exp > 0 ? exp : null))
        {
            var (validToken, refreshed) = await refresher.EnsureValidTokenAsync(
                email, access, refresh, exp > 0 ? exp : null, forceRefresh: false, context.RequestAborted);
            if (string.IsNullOrWhiteSpace(validToken))
            {
                refresher.ClearUser(email);
                await context.SignOutAsync(WebAuth.CookieScheme);
                context.Response.Redirect("/login");
                return;
            }
            if (refreshed is not null)
                await WebAuth.SignInCookieAsync(context, refreshed);
        }
    }

    if (!isPublic && context.User.Identity?.IsAuthenticated != true)
    {
        var returnUrl = path + context.Request.QueryString.Value;
        var target = string.IsNullOrEmpty(returnUrl) || returnUrl == "/"
            ? "/login"
            : $"/login?returnUrl={Uri.EscapeDataString(returnUrl)}";
        context.Response.Redirect(target);
        return;
    }

    if (context.User.Identity?.IsAuthenticated == true &&
        !string.IsNullOrWhiteSpace(context.User.FindFirst(WebAuth.RefreshClaim)?.Value) &&
        path.Equals("/login", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/");
        return;
    }

    if (context.User.Identity?.IsAuthenticated == true &&
        pagePermissions.TryGet(path, out var pagePermission) &&
        !context.User.HasPermission(pagePermission))
    {
        context.Response.Redirect("/");
        return;
    }
    await next();
});

// 运维面板代理响应改写（移除 iframe 阻断头 + Aspire base href / 重定向），须早于代理端点执行
app.UseOpsConsoleProxy();

// K8s 存活/就绪探针端点（匿名放行）
app.MapHealthChecks("/health/live").AllowAnonymous();

// 登录/登出/当前用户端点（Web 宿主 BFF）
app.MapWebAuthEndpoints();

// 同源 BFF API 反向代理（WASM 端调用 /api/* 时由本宿主注入 Bearer Token 转发给 Host.Api）
var moduleRoutes = builder.Configuration.GetSection("Api:ModuleRoutes").Get<Dictionary<string, string>>();
app.MapBffApiProxy(apiBaseUrl, moduleRoutes);

// 同源运维面板反向代理（YARP）：/headlamp/*、/cap/*、/aspire/* → 内部服务，路由各自带权限策略
app.MapReverseProxy();

// 同源 SignalR Hub 代理（LongPolling）：前端连 /hubs/notifications/*，本宿主注入 Cookie token 转发给 Host.Api
app.MapHubProxy(apiBaseUrl);

// WASM 端动态模块前端清单与 DLL 分发端点
app.MapModuleClientEndpoints();

// .NET 10 指纹静态 Web 资源映射（WASM _framework/*.wasm / *.js 等）
app.MapStaticAssets();

// Razor Components（同时启用 Server + WebAssembly，注册 Client 程序集 + 全部模块前端 RCL）
var additionalAssemblies = new List<Assembly> { typeof(ClientRoutes).Assembly };
additionalAssemblies.AddRange(moduleFrontends);

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies([.. additionalAssemblies]);

app.Run();
