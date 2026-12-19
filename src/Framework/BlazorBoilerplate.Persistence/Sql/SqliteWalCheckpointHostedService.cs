using Microsoft.Extensions.Hosting;

namespace BlazorBoilerplate.Persistence.Sql;

/// <summary>
/// <see cref="SqliteWalCheckpointService"/> 的宿主适配器：把检查点循环接入宿主生命周期，
/// 随应用启动/停止自动运行。实际逻辑由 <see cref="SqliteWalCheckpointService.RunAsync"/> 承担。
/// </summary>
public sealed class SqliteWalCheckpointHostedService(SqliteWalCheckpointService service) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => service.RunAsync(stoppingToken);
}
