using System.Collections.Concurrent;
using Cronos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling;

/// <summary>
/// 平台调度引擎（BackgroundService，零持久化）：
/// 每轮热读扫描间隔，对比注册表的 Cron 注册项维护 nextRun 映射，到期即经 ITaskRunner 执行（平台默认超时/重试策略）。
/// 单作业执行与调度异常全部隔离记录，不影响其他作业。
/// </summary>
public sealed class SchedulerEngine(
    ITaskJobRegistry registry,
    ITaskRunner runner,
    IConfiguration configuration,
    ILogger<SchedulerEngine> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _nextRuns = new(StringComparer.OrdinalIgnoreCase);

    private int ScanIntervalSeconds
        => configuration.GetSection(SchedulingOptions.SectionName).Get<SchedulingOptions>()?.ScanIntervalSeconds is int s and > 0
            ? s
            : 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("平台调度引擎已启动（扫描间隔 {Interval}s，支持热更新）", ScanIntervalSeconds);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(ScanIntervalSeconds), stoppingToken);
                try
                {
                    await RunDueJobsAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "平台调度引擎扫描异常（本轮跳过）");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 宿主停机，优雅退出
        }
        logger.LogInformation("平台调度引擎已停止");
    }

    private async Task RunDueJobsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var scheduled = registry.ScheduledJobs;

        // 摘除已注销的作业映射
        foreach (var key in _nextRuns.Keys)
            if (!scheduled.Any(s => s.JobName.Equals(key, StringComparison.OrdinalIgnoreCase)))
                _nextRuns.TryRemove(key, out _);

        foreach (var entry in scheduled)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var next = ParseNext(entry.Cron, entry.JobName);
                if (next is null)
                    continue;

                if (!_nextRuns.TryGetValue(entry.JobName, out var dueAt))
                {
                    // 新注册的作业：从当前时间起算首次触发点
                    _nextRuns[entry.JobName] = next.Value;
                    continue;
                }

                if (now < dueAt)
                    continue;

                var options = configuration.GetSection(SchedulingOptions.SectionName).Get<SchedulingOptions>()
                    ?? new SchedulingOptions();
                var result = await runner.RunAsync(entry.JobName,
                    new TaskRunRequest(null, true, options.TimeoutSeconds, options.MaxRetries), ct);
                if (!result.SkippedConcurrent)
                    logger.LogInformation("平台调度作业「{JobName}」执行{Result}（尝试 {Attempt} 次，{Duration}ms）",
                        entry.JobName, result.Success ? "成功" : "失败", result.Attempt, result.DurationMs);

                // 推进到下一次触发（落在本轮之后；错过多次只补一次）
                var following = ParseNext(entry.Cron, entry.JobName);
                _nextRuns[entry.JobName] = following ?? now.AddHours(1);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "平台调度作业「{JobName}」调度异常，跳过并继续", entry.JobName);
            }
        }
    }

    private DateTimeOffset? ParseNext(string cron, string jobName)
    {
        try
        {
            var expression = CronExpression.Parse(cron.Trim(), TaskJobRegistry.DetectFormat(cron));
            var next = expression.GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.Utc);
            return next is null ? null : new DateTimeOffset(next.Value, TimeSpan.Zero);
        }
        catch (CronFormatException ex)
        {
            logger.LogError("平台调度作业「{JobName}」Cron 表达式不合法：{Message}", jobName, ex.Message);
            return null;
        }
    }
}
