using Microsoft.Extensions.Logging;
using Platform.Tasks.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Application;

/// <summary>
/// 任务执行服务：把平台 ITaskRunner 的执行结果映射为 TaskRun 执行历史并持久化。
/// 两条路径：
/// - 请求路径（RunTaskNowHandler）：写入门作用域 ITaskDbContext（随 TransactionBehavior 环境事务提交，同库单连接避免自死锁）；
/// - 后台路径（TaskSchedulerHostedService）：经 <see cref="ExecuteWithFactoryAsync"/> 用 Func&lt;ITaskDbContext&gt; 工厂取库（无请求作用域，写入即时提交）。
/// Manual 且防重入撞车时抛 DomainRuleException（→ 409），定时调度返回 null（本轮跳过）。
/// </summary>
public sealed class TaskExecutionService(ITaskDbContext db, ITaskRunner runner, ILogger<TaskExecutionService> logger)
{
    /// <summary>请求路径：写入当前作用域 DbContext（不 Dispose，由请求作用域管理生命周期）。</summary>
    public async Task<TaskRun?> ExecuteAsync(TaskDefinition task, TaskTrigger trigger, CancellationToken ct = default)
    {
        var result = await RunAsync(task, trigger, runner, logger, ct);
        if (result is null)
            return null;
        var run = BuildRun(task, trigger, result);
        db.Runs.Add(run);
        await SqliteBusyRetry.ExecuteAsync(() => db.SaveChangesAsync(ct));
        return run;
    }

    /// <summary>后台路径：调度器经工厂取库写入（无请求作用域）。</summary>
    public static async Task<TaskRun?> ExecuteWithFactoryAsync(
        ITaskRunner runner, Func<ITaskDbContext> dbFactory, TaskDefinition task, TaskTrigger trigger,
        ILogger logger, CancellationToken ct = default)
    {
        var result = await RunAsync(task, trigger, runner, logger, ct);
        if (result is null)
            return null;
        var run = BuildRun(task, trigger, result);
        await using var db = dbFactory();
        db.Runs.Add(run);
        await SqliteBusyRetry.ExecuteAsync(() => db.SaveChangesAsync(ct));
        return run;
    }

    /// <summary>执行 + 防重入语义分流（两种路径共用）。</summary>
    private static async Task<TaskExecutionResult?> RunAsync(
        TaskDefinition task, TaskTrigger trigger, ITaskRunner runner, ILogger logger, CancellationToken ct)
    {
        var result = await runner.RunAsync(task.JobName,
            new TaskRunRequest(task.Payload, task.DisallowConcurrent, task.TimeoutSeconds, task.MaxRetries), ct);

        // 防重入跳过：手动触发转业务异常（409），定时调度静默跳过
        if (result.SkippedConcurrent)
        {
            if (trigger == TaskTrigger.Manual)
                throw new DomainRuleException("任务正在执行中，请稍后再试。");
            logger.LogWarning("定时任务「{Name}」上一次尚未结束（DisallowConcurrent=true），本轮调度跳过", task.Name);
            return null;
        }
        return result;
    }

    private static TaskRun BuildRun(TaskDefinition task, TaskTrigger trigger, TaskExecutionResult result)
    {
        var run = TaskRun.Start(task.Id, task.Name, trigger, result.StartedAtUtc.UtcDateTime);
        run.Complete(result.Success, result.Message, result.FinishedAtUtc.UtcDateTime, result.Attempt);
        return run;
    }
}
