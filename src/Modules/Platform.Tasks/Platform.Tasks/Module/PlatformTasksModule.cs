using Cronos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

using Platform.Tasks.Application;

namespace Platform.Tasks;

/// <summary>
/// 定时任务模块入口（DDD + CQRS）。
/// 模块独立 TaskDbContext（SQLite 独立文件 tasks.db）；
/// 调度执行核心已下沉平台（ITaskJobRegistry/ITaskRunner，见 BlazorBoilerplate.Scheduling），
/// 本模块保留任务定义、执行历史（TaskRun 账本）与管理 UI；模块卸载时贡献的作业由平台按 moduleId 自动摘除。
/// </summary>
public sealed class PlatformTasksModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler
        services.AddSmartCqrs(typeof(PlatformTasksModule).Assembly, typeof(ITaskDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 菜单公告器：manifest.menu → sf:menus 频道（Menus 模块订阅同步，BB 字符串频道范式）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        // 模块独立 TaskDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddSingleton<Func<Infrastructure.TaskDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.TaskDbContext(
                    DbOptionsFactory.Create<Infrastructure.TaskDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "tasks.db"));
            };
        });
        // 持久化抽象工厂：调度循环在后台线程运行（无请求作用域），执行历史经工厂取库
        services.AddSingleton<Func<Application.ITaskDbContext>>(sp =>
            sp.GetRequiredService<Func<Infrastructure.TaskDbContext>>());

        // 请求作用域 TaskDbContext（注入 IDispatcher 支持领域事件派发）+ ITaskDbContext 依赖倒置转发
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.TaskDbContext(
                DbOptionsFactory.Create<Infrastructure.TaskDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "tasks.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<Application.ITaskDbContext>(sp => sp.GetRequiredService<Infrastructure.TaskDbContext>());

        // 执行服务（作用域：注入请求作用域 ITaskDbContext，手动触发写入随环境事务提交）
        services.AddScoped<TaskExecutionService>();

        // 调度器以单例注册再转发给托管服务：扫描 tasks.db 到期任务并经执行服务落历史
        services.AddSingleton<TaskSchedulerHostedService>();
        services.AddHostedService(sp => sp.GetRequiredService<TaskSchedulerHostedService>());

        // 模块贡献作业到平台注册表（卸载时平台按 moduleId 自动摘除）
        services.AddHostedService(sp => new TaskJobRegistrationHostedService(
            sp.GetRequiredService<ITaskJobRegistry>(),
            context.Manifest.Id,
            sp.GetRequiredService<Func<Infrastructure.TaskDbContext>>(),
            sp.GetRequiredService<ISettingsService>()));

        // 启动建库（幂等）
        services.AddHostedService<TasksSeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>模块作业注册器：启动时把本模块贡献的作业（清理执行历史）注册到平台注册表。</summary>
public sealed class TaskJobRegistrationHostedService(
    ITaskJobRegistry registry,
    string moduleId,
    Func<Infrastructure.TaskDbContext> dbFactory,
    ISettingsService settings) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        registry.Register(new Infrastructure.PurgeTaskRunsJob(dbFactory, settings), moduleId);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>启动建库种子（幂等）：EnsureCreated + 默认心跳任务。</summary>
public sealed class TasksSeedHostedService(
    Func<Infrastructure.TaskDbContext> dbFactory,
    ILogger<TasksSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.MigrateAsync(cancellationToken);
            if (!await db.Tasks.AnyAsync(cancellationToken))
            {
                var next = CronExpression.Parse("0 * * * *", CronFormat.Standard)
                    .GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.Utc);
                var task = Domain.TaskDefinition.Create("系统心跳", "heartbeat", "0 * * * *", enabled: true, nextRunAt: next);
                db.Tasks.Add(task);
                await db.SaveChangesAsync(cancellationToken);
            }
            logger.LogInformation("定时任务模块数据就绪（tasks.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，任务建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
