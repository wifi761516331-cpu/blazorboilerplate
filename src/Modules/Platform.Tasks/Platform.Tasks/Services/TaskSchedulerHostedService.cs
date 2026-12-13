using Cronos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Tasks.Application;
using Platform.Tasks.Domain;
using Platform.Tasks.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks;

/// <summary>
/// 定时任务调度器（模块内 BackgroundService，持久化语义归属模块）：
/// 动态读取 tasks.scanIntervalSeconds（热更新生效），扫描 tasks.db 到期任务；
/// 执行核心（作业分发/超时/重试/防重入）委托平台 ITaskRunner，执行历史经 Func&lt;ITaskDbContext&gt; 工厂落库
/// （后台线程无请求作用域，不走环境事务；手动触发路径走作用域 DbContext 随环境事务提交）。
/// </summary>
public sealed class TaskSchedulerHostedService(
    Func<TaskDbContext> dbFactory,
    Func<ITaskDbContext> taskDbContextFactory,
    ITaskRunner runner,
    ISettingsService settings,
    ILogger<TaskSchedulerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var initialInterval = settings.GetInt("tasks.scanIntervalSeconds", 30, 5, 300);
        logger.LogInformation("定时任务调度器已启动（当前扫描间隔 {Interval}s，支持热更新）", initialInterval);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var intervalSeconds = settings.GetInt("tasks.scanIntervalSeconds", 30, 5, 300);
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
                try
                {
                    await RunDueTasksAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "定时任务扫描执行异常（本轮跳过）");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 宿主正常停机或模块卸载，优雅退出
        }
        logger.LogInformation("定时任务调度器已停止");
    }

    private async Task RunDueTasksAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        List<TaskDefinition> dueTasks;
        await using (var db = dbFactory())
        {
            dueTasks = await db.Tasks.AsNoTracking()
                .Where(t => t.Enabled && t.NextRunAt != null && t.NextRunAt <= now)
                .ToListAsync(ct);
        }

        foreach (var task in dueTasks)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // 后台路径：执行 + 历史落库（工厂取库，即时提交）
                var run = await TaskExecutionService.ExecuteWithFactoryAsync(
                    runner, taskDbContextFactory, task, TaskTrigger.Scheduled, logger, ct);
                if (run is null)
                    continue; // 跳过原因已由执行服务记录

                var next = CronExpression.Parse(task.Cron, CronFormat.Standard)
                    .GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.Utc);
                await using (var db = dbFactory())
                {
                    var entity = await db.Tasks.FirstOrDefaultAsync(t => t.Id == task.Id, ct);
                    if (entity is not null)
                    {
                        entity.MarkRan(run.StartedAt, next ?? DateTime.UtcNow.AddHours(1));
                        await SqliteBusyRetry.ExecuteAsync(() => db.SaveChangesAsync(ct));
                    }
                }

                logger.LogInformation("定时任务「{Name}」执行{Result}（尝试 {Attempt} 次，{Duration}ms）",
                    task.Name, run.Success ? "成功" : "失败", run.Attempt, run.DurationMs);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (DomainRuleException)
            {
                // 手动语义的防重入异常不会出现在调度路径，兜底忽略
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "定时任务「{Name}」调度异常，跳过并继续执行其余任务", task.Name);
            }
        }
    }
}
