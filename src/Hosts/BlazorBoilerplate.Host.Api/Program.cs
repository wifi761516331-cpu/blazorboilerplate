using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OData;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Clustering;
using BlazorBoilerplate.Host.Api.Auth;
using BlazorBoilerplate.Host.Api.Health;
using BlazorBoilerplate.Host.Api.Services;
using BlazorBoilerplate.ModuleRuntime;
using BlazorBoilerplate.Persistence;
using BlazorBoilerplate.FileStorage;
using BlazorBoilerplate.NotificationDelivery;
using BlazorBoilerplate.Scheduling;

var builder = WebApplication.CreateBuilder(args);

// MVC 控制器（不使用 Minimal API 端点）+ OData 查询（$filter/$orderby/$top/$skip/$count）
var mvcBuilder = builder.Services.AddControllers();
mvcBuilder.AddOData(o => o.EnableQueryFeatures());

// OpenAPI 文档（.NET 10 原生支持，开发环境暴露 /openapi/v1.json）
builder.Services.AddOpenApi();

// 反向代理转发头（X-Forwarded-For / X-Forwarded-Proto）：
// 默认信任 RFC1918 内网（BFF 容器所在网段），公网直连部署可用 ForwardedHeaders:KnownNetworks 收紧为具体代理网段
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var networks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>()
        ?? ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"];
    foreach (var cidr in networks)
    {
        var parts = cidr.Split('/');
        if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var address) && int.TryParse(parts[1], out var prefix))
            options.KnownIPNetworks.Add(new System.Net.IPNetwork(address, prefix));
    }
    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
    {
        if (IPAddress.TryParse(proxy, out var address))
            options.KnownProxies.Add(address);
    }
});

// 可配置 CORS 策略（appsettings: Cors:AllowedOrigins 非空时启用跨域白名单）
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("PlatformCors", policy =>
    {
        if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    });
});

// 全局限流保护：按客户端 IP + 敏感接口分区限流，防暴力破解与刷接口
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsJsonAsync(
            ApiResult.Fail("请求过于频繁，请稍后重试", StatusCodes.Status429TooManyRequests, context.HttpContext.TraceIdentifier),
            ct);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        var remote = httpContext.Connection.RemoteIpAddress;
        var ip = remote is null
            ? "unknown"
            : remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4().ToString() : remote.ToString();
        var path = httpContext.Request.Path;

        // 认证/首装测试等高敏端点采用更严格配额（30 次/分钟）
        if (path.StartsWithSegments("/api/auth/login") ||
            path.StartsWithSegments("/api/setup/test-connection"))
        {
            return RateLimitPartition.GetFixedWindowLimiter($"auth:{ip}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
        }

        // 常规 API（600 次/分钟）
        return RateLimitPartition.GetFixedWindowLimiter($"api:{ip}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 600,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});

// 平台数据目录（SQLite 库 / setup.json / auth.key / 本地文件存储的统一落盘根）
// 容器部署用 BlazorBoilerplate__DataDirectory=/data 指向独立卷；本地默认 {内容根}/data
var contentRootPath = builder.Environment.ContentRootPath;
var dataDirectory = PlatformDataDirectory.Resolve(builder.Configuration, contentRootPath);

// 持久化层：首装服务 + 设置服务 + ICurrentUser + TimeProvider
builder.Services.AddPersistence(builder.Configuration, contentRootPath);

// 平台文件存储：IFileStore 单例（local/s3），经模块桥接供所有模块使用
builder.Services.AddFileStorage(builder.Configuration, contentRootPath);

// 平台实时通知：SignalR Hub + 可插拔投递通道（零持久化），经桥接供所有模块推送/扩展通道
builder.Services.AddNotificationDelivery(builder.Configuration);

// 平台调度：作业注册表 + Cron 引擎 + 执行器（零持久化），经桥接供所有模块注册定时作业
builder.Services.AddScheduling(builder.Configuration);

// 健康检查探针（/health/live 存活、/health/ready 就绪）
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
    .AddCheck<ModuleRuntimeHealthCheck>("modules", tags: ["ready"]);

// 集群基础设施：配置了 Redis 时共享 DataProtection 密钥、Redis 连接、分布式锁与消费幂等存储
builder.Services.AddClustering(builder.Configuration);

// 分布式链路追踪与指标：OpenTelemetry + OTLP 导出（对接 Aspire Dashboard / Jaeger / SkyWalking）
builder.Services.AddObservability(builder.Configuration, defaultServiceName: "bb-api");

// 跨服务同步 HTTP 调用治理（超时 / 指数退避重试 / 熔断）：供模块与宿主调用下游微服务
builder.Services.AddResilientServiceClient("internal-service", builder.Configuration);

// 认证：自签 JWT Bearer（无 token 匿名放行，需登录端点各自标 [RequirePermission]）
builder.Services.AddAppAuthentication(contentRootPath, dataDirectory);

// 权限目录：汇总已加载模块 manifest 声明的权限点，供身份模块签发管理员全权限
builder.Services.AddSingleton<IPermissionCatalog, ModulePermissionCatalog>();

// 首装进度（内存态）：安装 API 与 /api/setup/progress 轮询端点共享
builder.Services.AddSingleton<BlazorBoilerplate.Host.Api.Controllers.SetupProgressState>();

// 首装门槛：未安装时不自动加载模块（安装完成后由 SetupController 即时激活）
SetupState setupState;
using (var bootLoggerFactory = LoggerFactory.Create(b => b.AddConsole()))
{
    var setupService = new SetupService(builder.Configuration, bootLoggerFactory.CreateLogger<SetupService>(), contentRootPath);
    setupState = setupService.GetState();
}
var isInstalled = setupState.Installed;

// 分布式事件总线：集群模式（PostgreSQL + Redis + EventBus:Enabled=true）走 CAP，否则自动降级为内存模式
builder.Services.AddDistributedEventBus(builder.Configuration, setupState.Provider, setupState.ConnectionString);

var runtime = builder.Services.AddModules(
    builder.Configuration, mvcBuilder.PartManager, autoLoad: isInstalled);

// 集群级模块热同步（仅配置了 Redis 时激活，单机模式零开销）
builder.Services.AddHostedService<ClusterModuleSyncHostedService>();

// nopCommerce/cogo-platform 范式：容器构建前，按 Order 升序执行模块自注册的服务（IModuleStartup.ConfigureServices）
runtime.ConfigureModuleServices(builder.Services, builder.Configuration);

var app = builder.Build();

// 全局统一异常处理（置于最外层：DomainRule / Validation / OData / Concurrency / 500 → 统一 ApiResult）
app.UsePlatformExceptionHandler();

// 反向代理转发头
app.UseForwardedHeaders();

if (allowedOrigins.Length > 0)
    app.UseCors("PlatformCors");

// 全局限流
app.UseRateLimiter();

// 首装引导门槛（未安装 → 除 /api/setup、/api/system/health、/health* 外全部 423）
app.UseSetupGate();

// 认证：解析 Bearer token → HttpContext.User（未携带 token 保持匿名）
app.UseAuthentication();
app.UseAuthorization();

// nopCommerce/cogo-platform 范式：按 Order 升序执行模块自配置的中间件（IModuleStartup.Configure）
runtime.ConfigureModulePipeline(app);

// 应用就绪后启动全部已加载模块（StartAsync）并登记宿主根容器
await runtime.StartLoadedModulesAsync(app.Services);

// 宿主优雅停机：逆序停止并排空所有已加载模块
app.Lifetime.ApplicationStopping.Register(() =>
{
    try { runtime.StopAllAsync().GetAwaiter().GetResult(); }
    catch { /* 停机阶段异常已在 StopAllAsync 内部记日志 */ }
});

// 健康检查探针（存活与就绪）
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                description = e.Value.Description
            })
        });
    }
});

// OpenAPI 文档（仅开发环境暴露）
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// 实时通知 Hub（[Authorize] JWT Bearer；握手 GET 需带 access_token query）
app.MapHub<NotificationHub>("/hubs/notifications");

// 控制器端点（模块端点已随 ApplicationPart 一并生效）
app.MapControllers();

// 注册全部已发现模块的 IRouteProvider（已加载模块直接复用程序集，未加载模块扫描后立即卸载临时 ALC）
runtime.RegisterAllModuleRoutes(app);

app.Run();
