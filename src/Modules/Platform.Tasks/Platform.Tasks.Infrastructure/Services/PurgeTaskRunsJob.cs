using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Tasks.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Infrastructure;

/// <summary>
/// 历史执行记录清理作业：按保留天数清理过期 TaskRuns（未传参时热读取 tasks.runHistoryRetentionDays）。
/// 依赖 tasks.db（模块自有数据），故留在 Tasks 模块而非平台内置；模块启动时经 TaskJobRegistrationHostedService 贡献到平台注册表。
/// </summary>
public sealed class PurgeTaskRunsJob(Func<TaskDbContext> dbFactory, ISettingsService settings) : ITaskJob
{
    public string Name => "purge-task-runs";
    public string DisplayName => "清理历史执行记录";
    public string Description => "按保留天数（retentionDays）自动清理过期的任务执行历史，未指定时使用模块配置中的保留天数。";
    public string DefaultPayload => "{\"retentionDays\":30}";

    public async Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
    {
        var retentionDays = settings.GetInt("tasks.runHistoryRetentionDays", 30, 1, 3650);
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
        var deleted = await db.Runs
            .Where(r => r.StartedAt < cutoff)
            .ExecuteDeleteAsync(ct);

        return (true, $"已清理 {deleted} 条超过 {retentionDays} 天的执行记录");
    }
}
