using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Caching;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence.Sql;

namespace BlazorBoilerplate.Persistence;

/// <summary>持久化层接入扩展（别名 PersistenceServiceCollectionExtensions，便于模块内消歧）。</summary>
public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// 注册首装服务与设置服务。
    /// PlatformDbContext 按首装配置动态构建（多库），故以工厂委托注册而非直接 AddDbContext。
    /// </summary>
    /// <param name="contentRootPath">宿主内容根目录：未配置数据目录时回退到 {contentRootPath}/data。</param>
    public static IServiceCollection AddSmartPersistence(
        this IServiceCollection services, IConfiguration configuration, string? contentRootPath = null)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICurrentUser, HttpContextCurrentUser>();

        services.AddSingleton(sp => new SetupService(
            configuration, sp.GetRequiredService<ILogger<SetupService>>(), contentRootPath));

        services.AddSingleton<ISettingsService>(sp => new SettingsService(
            () => CreateDbContext(configuration, sp),
            sp.GetRequiredService<ILogger<SettingsService>>(),
            sp.GetService<ICacheManager>()));

        // SQLite WAL 检查点后台服务：仅 SQLite 库需要（其它 Provider 的 WAL 由数据库自身管理）。
        // 数据目录依赖首装状态，故用工厂委托在启动时解析；非 SQLite 时注册一个空实现（不做任何事）。
        services.AddSingleton<SqliteWalCheckpointService>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed || !string.Equals(state.Provider, DbProviders.Sqlite, StringComparison.OrdinalIgnoreCase))
                return SqliteWalCheckpointService.Disabled(sp.GetRequiredService<ILogger<SqliteWalCheckpointService>>());

            return new SqliteWalCheckpointService(
                setup.DataDirectory,
                sp.GetRequiredService<ILogger<SqliteWalCheckpointService>>());
        });
        services.AddSingleton<SqliteWalCheckpointHostedService>();
        services.AddHostedService(sp => sp.GetRequiredService<SqliteWalCheckpointHostedService>());

        return services;
    }

    /// <summary>为设置服务创建当前配置下的 PlatformDbContext。</summary>
    public static PlatformDbContext CreateDbContext(IConfiguration configuration, IServiceProvider sp)
    {
        var setup = sp.GetRequiredService<SetupService>();
        var state = setup.GetState();
        if (!state.Installed)
            throw new InvalidOperationException("系统尚未安装，数据库不可用");
        return new PlatformDbContext(DbOptionsFactory.Create(state.Provider, state.ConnectionString, setup.DataDirectory));
    }

    /// <summary>
    /// 启用 EF Core 命令事务：登记当前 Scope 内解析的模块 DbContext，
    /// 由 <see cref="EfCoreTransactionManager"/> 统一 Begin/Commit/Rollback。
    /// 模块在 ConfigureServices 中调用一次即可（幂等）。
    /// </summary>
    public static IServiceCollection AddSmartCqrsEntityFramework(this IServiceCollection services)
    {
        services.TryAddScoped<DbContextTransactionRegistry>();
        services.TryAddScoped<ITransactionManager, EfCoreTransactionManager>();
        return services.AddSmartCqrsTransaction();
    }

    /// <summary>使用首装门槛中间件（未安装 → 423）。须在 MapControllers 之前调用。</summary>
    public static IApplicationBuilder UseSmartSetupGate(this IApplicationBuilder app) =>
        app.UseMiddleware<SetupGateMiddleware>();

    /// <summary>使用全局统一异常处理中间件（DomainRule/Validation/OData/Concurrency/500 → 统一 ApiResult JSON）。</summary>
    public static IApplicationBuilder UseSmartExceptionHandler(this IApplicationBuilder app) =>
        app.UseMiddleware<DomainRuleExceptionMiddleware>();

    /// <summary>兼容别名：等同于 <see cref="UseSmartExceptionHandler"/>。</summary>
    public static IApplicationBuilder UseSmartDomainRules(this IApplicationBuilder app) =>
        app.UseMiddleware<DomainRuleExceptionMiddleware>();
}
