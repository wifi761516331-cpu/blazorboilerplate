using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling.Jobs;

/// <summary>系统心跳作业（平台内置）：轻量健康自检（进程存活）。</summary>
public sealed class HeartbeatJob : ITaskJob
{
    public string Name => "heartbeat";
    public string DisplayName => "系统心跳";
    public string Description => "轻量进程存活检测，记录当前服务进程 PID。";
    public string DefaultPayload => "";

    public Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
        => Task.FromResult((true, $"心跳正常（进程 PID {Environment.ProcessId} 运行中）"));
}
