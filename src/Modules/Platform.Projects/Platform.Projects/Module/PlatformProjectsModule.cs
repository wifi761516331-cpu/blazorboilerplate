using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Projects.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Projects;

/// <summary>技能项目模块入口：SkillHub 技能榜单 + 技能"下载"入库 + 账户中心项目插槽。</summary>
public sealed class PlatformProjectsModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddSmartCqrs(typeof(PlatformProjectsModule).Assembly, typeof(IProjectsDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();
        services.AddMemoryCache();
        services.AddSingleton<HttpClient>(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
        services.AddSingleton<ISkillHubClient, Infrastructure.SkillHubClient>();

        // 模块独立 ProjectsDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.ProjectsDbContext(
                DbOptionsFactory.Create<Infrastructure.ProjectsDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "projects.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<IProjectsDbContext>(sp => sp.GetRequiredService<Infrastructure.ProjectsDbContext>());

        // 启动建库（幂等）
        services.AddHostedService<ProjectsSeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动建库（幂等）：EnsureCreated，无迁移文件。</summary>
public sealed class ProjectsSeedHostedService(
    IServiceProvider services,
    ILogger<ProjectsSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = services.CreateScope();
            await using var db = scope.ServiceProvider.GetRequiredService<Infrastructure.ProjectsDbContext>();
            await db.Database.EnsureCreatedAsync(cancellationToken);
            logger.LogInformation("项目模块数据就绪（projects.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，项目建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
