using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Clustering.Idempotency;
using BlazorBoilerplate.Clustering.Locking;
using Xunit;

namespace BlazorBoilerplate.Scheduling.Tests;

public sealed class DistributedSchedulerTests
{
    [Fact]
    public async Task Two_Scheduler_Replicas_Sharing_Distributed_Primitives_Execute_Same_Cron_Slot_Exactly_Once()
    {
        var sharedLock = new InMemoryDistributedLock();
        var sharedIdempotency = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);

        var executions = 0;
        var job = new CountingJob(() => Interlocked.Increment(ref executions));

        var registryA = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registryA.Register(job, cron: "*/1 * * * * *"); // 每秒触发
        var registryB = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registryB.Register(job, cron: "*/1 * * * * *");

        var runnerA = new TaskRunner(registryA, NullLogger<TaskRunner>.Instance);
        var runnerB = new TaskRunner(registryB, NullLogger<TaskRunner>.Instance);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BlazorBoilerplate:Scheduling:Enabled"] = "true",
                ["BlazorBoilerplate:Scheduling:ScanIntervalSeconds"] = "1",
                ["BlazorBoilerplate:Scheduling:TimeoutSeconds"] = "10"
            })
            .Build();

        var engineA = new SchedulerEngine(registryA, runnerA, config, NullLogger<SchedulerEngine>.Instance, sharedLock, sharedIdempotency);
        var engineB = new SchedulerEngine(registryB, runnerB, config, NullLogger<SchedulerEngine>.Instance, sharedLock, sharedIdempotency);

        var runDueMethod = typeof(SchedulerEngine).GetMethod("RunDueJobsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var nextRunsField = typeof(SchedulerEngine).GetField("_nextRuns", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // 模拟两副本计算到同一个已到期的 Cron 槽位（即使扫描循环错峰 100ms，也必须只执行一次）
        var dueAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        ((System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset>)nextRunsField.GetValue(engineA)!)[job.Name] = dueAt;
        ((System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset>)nextRunsField.GetValue(engineB)!)[job.Name] = dueAt;

        // 并发触发 + 错峰触发验证
        await Task.WhenAll(
            (Task)runDueMethod.Invoke(engineA, [CancellationToken.None])!,
            (Task)runDueMethod.Invoke(engineB, [CancellationToken.None])!);

        Assert.Equal(1, executions);

        // 即使副本 B 稍晚再次针对同一 dueAt 醒来，槽位已被认领，仍不会重复执行
        ((System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset>)nextRunsField.GetValue(engineB)!)[job.Name] = dueAt;
        await (Task)runDueMethod.Invoke(engineB, [CancellationToken.None])!;

        Assert.Equal(1, executions);
    }

    private sealed class CountingJob(Action onRun) : ITaskJob
    {
        public string Name => "distributed-demo-job";
        public string DisplayName => "Distributed Demo Job";
        public string Description => "Test job for distributed deduplication";
        public string DefaultPayload => "";

        public async Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct)
        {
            await Task.Delay(30, ct);
            onRun();
            return (true, "ok");
        }
    }
}
