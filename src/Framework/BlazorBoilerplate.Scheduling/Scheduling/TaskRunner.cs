using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling;

/// <summary>
/// 作业执行器：防重入（忽略大小写键=JobName）+ 自动 DI Scope（IScopedTaskJob）+ 单次超时（linked CTS）+ 带抖动指数退避重试。
/// 结果以 TaskExecutionResult 返回（不抛异常），持久化与手动/定时语义由调用方处理。
/// </summary>
public sealed class TaskRunner(
    ITaskJobRegistry registry,
    ILogger<TaskRunner> logger,
    IServiceScopeFactory? scopeFactory = null,
    TimeProvider? timeProvider = null) : ITaskRunner
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);

    public async Task<TaskExecutionResult> RunAsync(string jobName, TaskRunRequest request, CancellationToken ct = default)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var startedAt = clock.GetUtcNow();
        if (!registry.TryGet(jobName, out var job) || job is null)
            return new TaskExecutionResult(false, $"作业「{jobName}」未注册。", 1, startedAt, clock.GetUtcNow(), 0);

        if (request.DisallowConcurrent && !_running.TryAdd(jobName, 0))
        {
            logger.LogWarning("作业「{JobName}」正在执行中（防重入），本次跳过", jobName);
            return new TaskExecutionResult(false, "作业正在执行中，本次跳过（防重入）。", 1,
                startedAt, clock.GetUtcNow(), 0, SkippedConcurrent: true);
        }

        var maxAttempts = Math.Clamp(request.MaxRetries, 0, 5) + 1;
        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 5, 3600);
        var success = false;
        var finalMessage = "";
        var finalAttempt = 1;

        try
        {
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                finalAttempt = attempt;
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

                try
                {
                    (bool ok, string msg) outcome;
                    if (job is IScopedTaskJob scopedJob && scopeFactory is not null)
                    {
                        await using var scope = scopeFactory.CreateAsyncScope();
                        outcome = await scopedJob.ExecuteAsync(scope.ServiceProvider, request.Payload, timeoutCts.Token);
                    }
                    else
                    {
                        outcome = await job.ExecuteAsync(request.Payload, timeoutCts.Token);
                    }

                    success = outcome.ok;
                    finalMessage = outcome.msg;
                    if (success)
                        break;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    success = false;
                    finalMessage = $"执行超时（>{timeoutSeconds}s）";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    success = false;
                    finalMessage = $"执行异常：{ex.Message}";
                }

                if (attempt < maxAttempts)
                {
                    // 指数退避 + 0~25% 随机抖动，避免雪崩重试
                    var baseDelay = Math.Pow(2, attempt); // 2s, 4s, 8s, 16s, 32s
                    var delaySeconds = baseDelay * (1.0 + Random.Shared.NextDouble() * 0.25);
                    logger.LogWarning("作业「{JobName}」第 {Attempt} 次执行失败（{Message}），{Delay:F1}s 后重试",
                        jobName, attempt, finalMessage, delaySeconds);
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
                }
            }
        }
        finally
        {
            if (request.DisallowConcurrent)
                _running.TryRemove(jobName, out _);
        }

        if (!success)
            logger.LogError("作业「{JobName}」执行最终失败（共尝试 {Attempts} 次）：{Message}",
                jobName, finalAttempt, finalMessage);

        var finishedAt = clock.GetUtcNow();
        return new TaskExecutionResult(success, finalMessage, finalAttempt, startedAt, finishedAt,
            (long)(finishedAt - startedAt).TotalMilliseconds);
    }
}
