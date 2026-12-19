using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Localization.Application;
using Platform.Localization.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Localization;

/// <summary>
/// 多语言管理模块入口（DDD + CQRS + 独立 localization.db）。
/// 融合 Smartstore 与 blazorboilerplate：支持热装卸、菜单公告、自动建库播种默认语言与内置词典。
/// </summary>
public sealed class PlatformLocalizationModule : IModule, IConfigurable
{
    public string ConfigurationRoute => "/localization";

    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddSmartCqrs(typeof(PlatformLocalizationModule).Assembly, typeof(ILocalizationDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        services.AddHostedService(sp => new ModuleMenuAnnouncer(
            context,
            sp.GetRequiredService<IChannelBus>(),
            sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        services.AddSingleton<Func<LocalizationDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new LocalizationDbContext(
                    DbOptionsFactory.Create<LocalizationDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "localization.db"));
            };
        });
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new LocalizationDbContext(
                DbOptionsFactory.Create<LocalizationDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "localization.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<ILocalizationDbContext>(sp => sp.GetRequiredService<LocalizationDbContext>());
        services.AddScoped<IBuiltInLocalizationProvider, BuiltInLocalizationProvider>();
        services.AddHostedService<LocalizationChannelSubscriber>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动建库与默认语言/词典种子（幂等）。</summary>
public sealed class LocalizationSeedHostedService(
    Func<LocalizationDbContext> dbFactory,
    IHostEnvironment hostEnv,
    IConfiguration configuration,
    ILogger<LocalizationSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.EnsureSeededAsync(hostEnv, configuration, cancellationToken);
            logger.LogInformation("多语言模块数据就绪（localization.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，多语言建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

