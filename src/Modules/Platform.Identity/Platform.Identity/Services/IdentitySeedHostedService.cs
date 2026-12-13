using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Identity.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity;

/// <summary>
/// 身份模块启动种子（HostedService，幂等）：
/// Migrate 建库 → Administrators 系统角色（权限全集）→ 初始管理员（邮箱来自首装向导，默认密码 admin123）。
/// </summary>
public sealed class IdentitySeedHostedService(IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dbFactory = services.GetRequiredService<Func<IdentityDbContext>>();
            var platformDbFactory = services.GetRequiredService<Func<PlatformDbContext>>();
            var permissionCatalog = services.GetRequiredService<IPermissionCatalog>();
            var setupService = services.GetService<SetupService>();

            await using var db = dbFactory();
            await using var platformDb = platformDbFactory();
            await db.EnsureCreatedAndSeedAsync(platformDb, permissionCatalog, setupService, cancellationToken);
            Console.WriteLine("[Platform.Identity] 身份库就绪（ Administrators / 初始管理员已种子）");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Platform.Identity] 种子失败：{ex.Message}");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
