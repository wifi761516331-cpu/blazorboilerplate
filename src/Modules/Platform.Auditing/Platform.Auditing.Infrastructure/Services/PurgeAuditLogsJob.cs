using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Auditing.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Infrastructure;

/// <summary>
/// 审计日志保留期清理作业：按保留天数自动删除过期审计日志。
/// 依赖 auditing.db（模块自有数据），故留在 Auditing 模块而非平台内置。
/// 未指定保留天数时热读取模块配置 auditing.retentionDays（默认 90 天）。
///
/// 调度方式：模块启动时经 AuditingJobRegistrationHostedService 以 Cron 注册到平台注册表，
/// 由 Platform.Tasks 的调度引擎周期性触发（每日凌晨 3:17，避开整点高峰）。
/// </summary>
public sealed class PurgeAuditLogsJob(Func<AuditDbContext> dbFactory, ISettingsService settings) : ITaskJob
{
    public string Name => "purge-audit-logs";
    public string DisplayName => "清理过期审计日志";
    public string Description => "按保留天数（retentionDays）自动清理过期的审计日志，未指定时使用模块配置中的保留天数。";
    public string DefaultPayload => "{\"retentionDays\":90}";

    /// <summary>默认调度表达式：每日 03:17 执行（避开整点，减少与其它任务的竞争）。</summary>
    public const string DefaultCron = "17 3 * * *";

    public async Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
    {
        var retentionDays = await settings.GetIntAsync("auditing.retentionDays", 90, 1, 3650, ct);
        if (!string.IsNullOrWhiteSpace(payload))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.TryGetProperty("retentionDays", out var daysEl) && daysEl.TryGetInt32(out var parsed))
                    retentionDays = Math.Clamp(parsed, 1, 3650);
            }
            catch (JsonException ex)
            {
                return (false, $"参数 JSON 格式无效：{ex.Message}");
            }
        }

        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        await using var db = dbFactory();
        var deleted = await db.AuditLogs
            .Where(r => r.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(ct);

        return (true, $"已清理 {deleted} 条超过 {retentionDays} 天的审计日志");
    }
}
