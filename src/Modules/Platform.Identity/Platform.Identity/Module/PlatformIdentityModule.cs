using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Identity.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity;

/// <summary>
/// 用户与权限模块入口（DDD + CQRS）。
/// 域模型：User / Role 聚合（创建/变更抛出域事件）；
/// 应用层：用户与角色命令经自研 Dispatcher 管线执行；
/// 基础设施：模块独立 IdentityDbContext（SQLite 独立文件 identity.db，多库一致），
/// 首装种子：Administrators 系统角色 + 初始管理员（邮箱来自首装向导）。
/// </summary>
public sealed class PlatformIdentityModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler 与域事件处理器
        services.AddSmartCqrs(typeof(PlatformIdentityModule).Assembly, typeof(IIdentityDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 菜单公告器：manifest.menu → sf:menus 频道（Menus 模块订阅同步，BB 字符串频道范式）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        // PlatformDbContext 工厂（读首装登记的管理员邮箱等平台设置）
        services.AddSingleton<Func<PlatformDbContext>>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            return () => PersistenceServiceCollectionExtensions.CreateDbContext(configuration, sp);
        });

        // 模块独立 IdentityDbContext 工厂（独立 SQLite 文件，避免共享库 EnsureCreated 跳过建表）
        // Provider/连接串与首装一致：从 SetupService（data/setup.json）读取
        services.AddSingleton<Func<Infrastructure.IdentityDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.IdentityDbContext(
                    DbOptionsFactory.Create<Infrastructure.IdentityDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "identity.db"));
            };
        });

        // 请求作用域 DbContext（注入 IDispatcher 自动派发聚合领域事件；Controller / CQRS Handler 仅依赖接口抽象）
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.IdentityDbContext(
                DbOptionsFactory.Create<Infrastructure.IdentityDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "identity.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<IIdentityDbContext>(sp => sp.GetRequiredService<Infrastructure.IdentityDbContext>());
        services.AddScoped(sp => sp.GetRequiredService<Func<PlatformDbContext>>()());
        services.AddScoped<IPlatformDbContext>(sp => sp.GetRequiredService<PlatformDbContext>());
        // 组织数据权限上下文：身份模块实现，框架层与各业务模块的 DbContext 只依赖 IOrganizationContext 契约。
        // 单例外壳（内部用 IServiceScopeFactory 查库）+ 请求级缓存，可安全桥接给运行期动态模块。
        services.AddSingleton<BlazorBoilerplate.Abstractions.Organization.IOrganizationContext,
            Application.Services.OrganizationContext>();
        // 头像字节走宿主桥接的平台 IFileStore（local/s3），模块内不再自带本地磁盘实现。

        // 自签 JWT（与宿主共用 Abstractions 实现 + 同一 data/auth.key；模块签发、宿主校验）
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var configuration = sp.GetRequiredService<IConfiguration>();
            var dataDirectory = PlatformDataDirectory.Resolve(configuration, env.ContentRootPath);
            return new JwtTokenService(env.ContentRootPath, keyDirectory: dataDirectory);
        });

        // 启动种子（幂等）：建库 + 系统角色/权限全集/初始管理员
        services.AddHostedService<IdentitySeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
