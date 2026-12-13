using System.Reflection;
using Microsoft.AspNetCore.OData;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Api.Auth;
using BlazorBoilerplate.ModuleRuntime;
using BlazorBoilerplate.Persistence;
using BlazorBoilerplate.FileStorage;
using BlazorBoilerplate.Realtime;
using BlazorBoilerplate.Scheduling;

var builder = WebApplication.CreateBuilder(args);

// MVC 控制器（不使用 Minimal API 端点）+ OData 查询（$filter/$orderby/$top/$skip/$count）
var mvcBuilder = builder.Services.AddControllers();
mvcBuilder.AddOData(o => o.EnableQueryFeatures());

// 持久化层：首装服务 + 设置服务
builder.Services.AddSmartPersistence(builder.Configuration);

// 平台文件存储：IFileStore 单例（local/s3），经模块桥接供所有模块使用
builder.Services.AddSmartFileStorage(builder.Configuration);

// 平台实时通知：SignalR Hub + 可插拔投递通道（零持久化），经桥接供所有模块推送/扩展通道
builder.Services.AddSmartRealtime(builder.Configuration);

// 平台调度：作业注册表 + Cron 引擎 + 执行器（零持久化），经桥接供所有模块注册定时作业
builder.Services.AddSmartScheduling(builder.Configuration);

// 认证：自签 JWT Bearer（无 token 匿名放行，需登录端点各自标 [RequirePermission]）
builder.Services.AddAppAuthentication(builder.Environment.ContentRootPath);

// 权限目录：汇总已加载模块 manifest 声明的权限点，供身份模块签发管理员全权限
builder.Services.AddSingleton<IPermissionCatalog, ModulePermissionCatalog>();

// 首装进度（内存态）：安装 API 与 /api/setup/progress 轮询端点共享
builder.Services.AddSingleton<BlazorBoilerplate.Host.Api.Controllers.SetupProgressState>();

// 首装门槛：未安装时不自动加载模块（安装完成后由 SetupController 即时激活）
var bootLogger = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<SetupService>();
var setupService = new SetupService(builder.Configuration, bootLogger);
var runtime = builder.Services.AddSmartModules(
    builder.Configuration, mvcBuilder.PartManager, autoLoad: setupService.IsInstalled);

// nopCommerce/cogo-platform 范式：容器构建前，按 Order 升序执行模块自注册的服务（IModuleStartup.ConfigureServices）
runtime.ConfigureModuleServices(builder.Services, builder.Configuration);

var app = builder.Build();

// 首装引导门槛（未安装 → 除 /api/setup、/api/system/health 外全部 423）
app.UseSmartSetupGate();

// 业务规则拒绝统一出口（DomainRuleException → 409 + JSON 消息，不再裸 500）
app.UseSmartDomainRules();

// 认证：解析 Bearer token → HttpContext.User（未携带 token 保持匿名）
app.UseAuthentication();
app.UseAuthorization();

// nopCommerce/cogo-platform 范式：按 Order 升序执行模块自配置的中间件（IModuleStartup.Configure）
runtime.ConfigureModulePipeline(app);

// 应用就绪后启动全部已加载模块（StartAsync）
await runtime.StartLoadedModulesAsync(app.Services);

// 实时通知 Hub（[Authorize] JWT Bearer；握手 GET 需带 access_token query）
app.MapHub<NotificationHub>("/hubs/notifications");

// 控制器端点（模块端点已随 ApplicationPart 一并生效）
app.MapControllers();

// nopCommerce 范式：扫描全部已发现模块（含未加载）的 IRouteProvider，按 Priority 降序贡献全局端点。
// 路由模板启动期一次注册（与 ALC 类型身份无关）——首装/动态安装的模块控制器经 ApplicationPart
// 热注册即可立即命中路由，无需重启宿主。
var routeProviders = runtime.ScanAllRouteProviders();
foreach (var provider in routeProviders.OrderByDescending(p => p.Priority))
    provider.RegisterRoutes(app);

app.Run();
