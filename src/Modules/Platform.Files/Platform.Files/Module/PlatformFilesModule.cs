using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

using Platform.Files.Application;

namespace Platform.Files;

/// <summary>
/// 文件存储模块入口（DDD + CQRS）。
/// 模块独立 FileDbContext（SQLite 独立文件 files.db）保管元数据；
/// 物理内容由 IFileStorage 抽象保管（当前实现：本地磁盘 data/files/）。
/// </summary>
public sealed class PlatformFilesModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler
        services.AddSmartCqrs(typeof(PlatformFilesModule).Assembly, typeof(IFileDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 菜单公告器：manifest.menu → sf:menus 频道（Menus 模块订阅同步，BB 字符串频道范式）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        // 外部文件登记：订阅 sf:files/register/，头像等模块只在已安装本模块时才写入 StoredFile 元数据
        services.AddHostedService<Infrastructure.FileRecordChannelSubscriber>();

        // 模块独立 FileDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddSingleton<Func<Infrastructure.FileDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.FileDbContext(
                    DbOptionsFactory.Create<Infrastructure.FileDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "files.db"));
            };
        });

        // 请求作用域 FileDbContext（注入 IDispatcher 支持领域事件派发）+ IFileDbContext 依赖倒置转发
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.FileDbContext(
                DbOptionsFactory.Create<Infrastructure.FileDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "files.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<Application.IFileDbContext>(sp => sp.GetRequiredService<Infrastructure.FileDbContext>());

        // 文件字节存储由宿主平台 IFileStore 提供（经 BridgeHostServices 桥接单例），模块不再自带实现。

        // 启动建库（幂等）
        services.AddHostedService<FilesSeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动建库种子（幂等）：EnsureCreated。</summary>
public sealed class FilesSeedHostedService(
    Func<Infrastructure.FileDbContext> dbFactory,
    ILogger<FilesSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.MigrateAsync(cancellationToken);
            logger.LogInformation("文件模块数据就绪（files.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，文件建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
