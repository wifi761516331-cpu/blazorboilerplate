using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

using Platform.Auditing.Application;

namespace Platform.Auditing;

/// <summary>
/// 审计日志模块入口（DDD + CQRS）。
/// 审计事件 append-only：模块独立 AuditDbContext（SQLite 独立文件 auditing.db），
/// 启动时建库并写系统初始化事件；查询经 OData 投影，清理按保留期执行。
/// </summary>
public sealed class PlatformAuditingModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler
        services.AddSmartCqrs(typeof(PlatformAuditingModule).Assembly, typeof(IAuditDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 菜单公告器：manifest.menu → sf:menus 频道（Menus 模块订阅同步，BB 字符串频道范式）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        // 模块独立 AuditDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddSingleton<Func<Infrastructure.AuditDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.AuditDbContext(
                    DbOptionsFactory.Create<Infrastructure.AuditDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "auditing.db"));
            };
        });

        // 请求作用域 AuditDbContext（注入 IDispatcher 支持领域事件派发）+ IAuditDbContext 依赖倒置转发
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.AuditDbContext(
                DbOptionsFactory.Create<Infrastructure.AuditDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "auditing.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<Application.IAuditDbContext>(sp => sp.GetRequiredService<Infrastructure.AuditDbContext>());

        // 启动建库（幂等）
        services.AddHostedService<AuditingSeedHostedService>();

        // 审计日志保留期清理作业：注册到平台作业注册表（带 Cron，由调度引擎每日触发）。
        // 依赖 Platform.Tasks 模块提供调度能力；未安装 Tasks 时注册表不存在，作业静默跳过。
        services.AddHostedService(sp => new AuditingJobRegistrationHostedService(
            sp.GetRequiredService<ITaskJobRegistry>(),
            sp.GetRequiredService<Func<Infrastructure.AuditDbContext>>(),
            sp.GetRequiredService<ISettingsService>()));
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>审计日志模块作业注册器：启动时把保留期清理作业注册到平台注册表（含 Cron 调度）。</summary>
public sealed class AuditingJobRegistrationHostedService(
    ITaskJobRegistry registry,
    Func<Infrastructure.AuditDbContext> dbFactory,
    ISettingsService settings) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        registry.Register(
            new Infrastructure.PurgeAuditLogsJob(dbFactory, settings),
            moduleId: "auditing",
            cron: Infrastructure.PurgeAuditLogsJob.DefaultCron);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>启动建库种子（幂等）：EnsureCreated + 系统初始化事件。</summary>
public sealed class AuditingSeedHostedService(
    Func<Infrastructure.AuditDbContext> dbFactory,
    ILogger<AuditingSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.MigrateAsync(cancellationToken);
            if (!await db.AuditLogs.AnyAsync(cancellationToken))
            {
                var entry = Domain.AuditLog.Create(
                    "System", "Platform", "system", "审计模块初始化完成，开始记录系统事件。");
                db.AuditLogs.Add(entry);
                await db.SaveChangesAsync(cancellationToken);
            }
            logger.LogInformation("审计模块数据就绪（auditing.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，审计建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
