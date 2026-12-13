using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling;

/// <summary>
/// 作业执行器：防重入（键=JobName）+ 单次超时（linked CTS）+ 指数退避重试（2s/4s/…）。
/// 结果以 TaskExecutionResult 返回（不抛异常），持久化与手动/定时语义由调用方处理。
/// </summary>
public sealed class TaskRunner(ITaskJobRegistry registry, ILogger<TaskRunner> logger) : ITaskRunner
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _running = new();

    public async Task<TaskExecutionResult> RunAsync(string jobName, TaskRunRequest request, CancellationToken ct = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        if (!registry.TryGet(jobName, out var job) || job is null)
            return new TaskExecutionResult(false, $"作业「{jobName}」未注册。", 1, startedAt, DateTimeOffset.UtcNow, 0);

        if (request.DisallowConcurrent && !_running.TryAdd(jobName, 0))
        {
            logger.LogWarning("作业「{JobName}」正在执行中（防重入），本次跳过", jobName);
            return new TaskExecutionResult(false, "作业正在执行中，本次跳过（防重入）。", 1,
                startedAt, DateTimeOffset.UtcNow, 0, SkippedConcurrent: true);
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
                    var (ok, msg) = await job.ExecuteAsync(request.Payload, timeoutCts.Token);
                    success = ok;
                    finalMessage = msg;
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
                    var delaySeconds = Math.Pow(2, attempt); // 2s, 4s, 8s, 16s, 32s
                    logger.LogWarning("作业「{JobName}」第 {Attempt} 次执行失败（{Message}），{Delay}s 后重试",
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

        var finishedAt = DateTimeOffset.UtcNow;
        return new TaskExecutionResult(success, finalMessage, finalAttempt, startedAt, finishedAt,
            (long)(finishedAt - startedAt).TotalMilliseconds);
    }
}
