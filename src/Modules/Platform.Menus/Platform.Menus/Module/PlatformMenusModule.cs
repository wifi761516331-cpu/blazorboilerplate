using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

using Platform.Menus.Application;

namespace Platform.Menus;

/// <summary>
/// 菜单管理模块入口（DDD + CQRS）。
/// 模块独立 MenuDbContext（SQLite 独立文件 menus.db，ADR-0003）；
/// 域模型：Menu 菜单集 + MenuItem 树形菜单项（Smartstore Menus 精简版）。
/// 模块菜单注入（BB 字符串频道范式）：本模块作为订阅方监听 sf:menus/ 频道，
/// 各模块（含本模块自己）启动时把 manifest.menu 公告出去，这里解释载荷同步落库；
/// 系统菜单 admin-sidebar 由首个公告自动创建，无启动种子硬编码。
/// </summary>
public sealed class PlatformMenusModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler
        services.AddSmartCqrs(typeof(PlatformMenusModule).Assembly, typeof(IMenuDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 模块独立 MenuDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddSingleton<Func<Infrastructure.MenuDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.MenuDbContext(
                    DbOptionsFactory.Create<Infrastructure.MenuDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "menus.db"));
            };
        });
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.MenuDbContext(
                DbOptionsFactory.Create<Infrastructure.MenuDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "menus.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<Application.IMenuDbContext>(sp => sp.GetRequiredService<Infrastructure.MenuDbContext>());

        // 订阅方：解释各模块公告的菜单载荷，同步进 admin-sidebar
        services.AddHostedService<Infrastructure.MenusChannelSubscriber>();

        // 发布方：本模块自己的菜单声明（manifest.menu → sf:menus/upsert/menus）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context,
            sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
