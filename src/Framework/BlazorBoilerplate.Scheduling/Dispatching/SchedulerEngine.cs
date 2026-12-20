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
        var enabled = configuration.GetSection(SchedulingOptions.SectionName).Get<SchedulingOptions>()?.Enabled ?? true;
        if (!enabled)
        {
            logger.LogInformation("平台调度引擎已禁用（{Section}:Enabled=false），本副本不执行定时作业", SchedulingOptions.SectionName);
            return;
        }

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

        var options = configuration.GetSection(SchedulingOptions.SectionName).Get<SchedulingOptions>()
            ?? new SchedulingOptions();
        var dueEntries = new List<ScheduledJobEntry>();

        foreach (var entry in scheduled)
        {
            ct.ThrowIfCancellationRequested();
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

            // 先推进到下一次触发，再并发执行，防止慢作业阻塞扫描循环
            _nextRuns[entry.JobName] = next.Value;
            dueEntries.Add(entry);
        }

        if (dueEntries.Count == 0)
            return;

        var maxConcurrency = Math.Clamp(options.MaxConcurrentJobs, 1, 32);
        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var tasks = dueEntries.Select(async entry =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                var result = await runner.RunAsync(entry.JobName,
                    new TaskRunRequest(null, true, options.TimeoutSeconds, options.MaxRetries), ct);
                if (!result.SkippedConcurrent)
                {
                    if (result.Success)
                        logger.LogInformation("平台调度作业「{JobName}」执行成功（尝试 {Attempt} 次，{Duration}ms）",
                            entry.JobName, result.Attempt, result.DurationMs);
                    else
                        logger.LogWarning("平台调度作业「{JobName}」执行失败（尝试 {Attempt} 次，{Duration}ms）：{Message}",
                            entry.JobName, result.Attempt, result.DurationMs, result.Message);
                }

                // 推进到本轮完成后的下一次触发（错过多次只补一次）
                var following = ParseNext(entry.Cron, entry.JobName);
                _nextRuns[entry.JobName] = following ?? DateTimeOffset.UtcNow.AddHours(1);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "平台调度作业「{JobName}」调度异常，跳过并继续", entry.JobName);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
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
