using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Articles.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Articles;

/// <summary>科技资讯模块入口：本地 RSS 聚合 + 每日刷新 + 账户中心文章插槽。</summary>
public sealed class PlatformArticlesModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddSmartCqrs(typeof(PlatformArticlesModule).Assembly, typeof(IArticleDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        services.AddSingleton<Func<Infrastructure.ArticleDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.ArticleDbContext(
                    DbOptionsFactory.Create<Infrastructure.ArticleDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "articles.db"));
            };
        });

        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.ArticleDbContext(
                DbOptionsFactory.Create<Infrastructure.ArticleDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "articles.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<IArticleDbContext>(sp => sp.GetRequiredService<Infrastructure.ArticleDbContext>());

        services.AddSingleton<ITechNewsFetcher>(sp =>
            new Infrastructure.TechNewsFetcher(
                sp.GetRequiredService<Func<Infrastructure.ArticleDbContext>>(),
                sp.GetRequiredService<ILogger<Infrastructure.TechNewsFetcher>>()));

        services.AddHostedService<TechNewsDailyRefreshService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动首抓 + 每 24 小时刷新（失败只记日志，不影响模块加载）。</summary>
public sealed class TechNewsDailyRefreshService(
    ITechNewsFetcher fetcher,
    ILogger<TechNewsDailyRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshOnceAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RefreshOnceAsync(stoppingToken);
    }

    private async Task RefreshOnceAsync(CancellationToken ct)
    {
        try
        {
            var count = await fetcher.RefreshAsync(ct);
            logger.LogInformation("科技资讯已刷新：{Count} 条", count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            logger.LogInformation(ex, "科技资讯刷新跳过（系统未安装或网络不可用）");
        }
    }
}
