using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Scheduling;
using BlazorBoilerplate.Scheduling.Jobs;
using Xunit;

namespace BlazorBoilerplate.Scheduling.Tests;

/// <summary>可配置行为的测试作业。</summary>
public sealed class FakeJob(string name, Func<string?, CancellationToken, Task<(bool, string)>> behavior, string? cron = null)
    : ITaskJob
{
    public string Name => name;
    public string DisplayName => name;
    public string Description => "test";
    public string DefaultPayload => "";

    public Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
        => behavior(payload, ct);
}

public sealed class TaskJobRegistryTests
{
    private static TaskJobRegistry CreateRegistry()
        => new(NullLogger<TaskJobRegistry>.Instance);

    [Fact]
    public void Register_And_TryGet_RoundTrip()
    {
        var registry = CreateRegistry();
        var job = new FakeJob("demo-job", (_, _) => Task.FromResult((true, "ok")));
        registry.Register(job, "module-a");

        Assert.True(registry.Exists("demo-job"));
        Assert.True(registry.Exists("DEMO-JOB")); // 不区分大小写
        Assert.True(registry.TryGet("demo-job", out var resolved));
        Assert.Same(job, resolved);
        Assert.Contains("demo-job", registry.JobNames);
        Assert.Single(registry.Jobs);
    }

    [Fact]
    public void Register_Duplicate_Name_Throws()
    {
        var registry = CreateRegistry();
        registry.Register(new FakeJob("dup", (_, _) => Task.FromResult((true, ""))), "module-a");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeJob("dup", (_, _) => Task.FromResult((true, ""))), "module-b"));
        Assert.Contains("dup", ex.Message);
    }

    [Fact]
    public void Register_Invalid_Cron_Throws()
    {
        var registry = CreateRegistry();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeJob("bad-cron", (_, _) => Task.FromResult((true, ""))), "module-a", cron: "not a cron"));
        Assert.Contains("bad-cron", ex.Message);
    }

    [Fact]
    public void UnregisterModule_Removes_Only_That_Module()
    {
        var registry = CreateRegistry();
        registry.Register(new FakeJob("job-a", (_, _) => Task.FromResult((true, ""))), "module-a");
        registry.Register(new FakeJob("job-b", (_, _) => Task.FromResult((true, ""))), "module-b");
        registry.Register(new FakeJob("job-p", (_, _) => Task.FromResult((true, ""))), SchedulingConstants.PlatformModuleId);

        registry.UnregisterModule("module-a");

        Assert.False(registry.Exists("job-a"));
        Assert.True(registry.Exists("job-b"));
        Assert.True(registry.Exists("job-p")); // 平台作业免疫

        registry.UnregisterModule(SchedulingConstants.PlatformModuleId);
        Assert.True(registry.Exists("job-p")); // 显式摘除平台模块同样免疫
    }

    [Fact]
    public void ScheduledJobs_Lists_Only_Cron_Entries()
    {
        var registry = CreateRegistry();
        registry.Register(new FakeJob("with-cron", (_, _) => Task.FromResult((true, ""))), "module-a", cron: "*/1 * * * * *");
        registry.Register(new FakeJob("no-cron", (_, _) => Task.FromResult((true, ""))), "module-a");

        var scheduled = Assert.Single(registry.ScheduledJobs);
        Assert.Equal("with-cron", scheduled.JobName);
        Assert.Equal("*/1 * * * * *", scheduled.Cron);
    }

    [Fact]
    public async Task Concurrent_Register_Does_Not_Corrupt_State()
    {
        var registry = CreateRegistry();
        var tasks = Enumerable.Range(0, 50).Select(i => Task.Run(() =>
        {
            try { registry.Register(new FakeJob($"job-{i}", (_, _) => Task.FromResult((true, ""))), "m"); }
            catch (InvalidOperationException) { /* 重名（理论不应发生）*/ }
        })).ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(50, registry.JobNames.Count);
    }

    [Theory]
    [InlineData("0 * * * *", Cronos.CronFormat.Standard)]
    [InlineData("*/1 * * * * *", Cronos.CronFormat.IncludeSeconds)]
    public void DetectFormat_5_Fields_Standard_6_Fields_IncludeSeconds(string cron, Cronos.CronFormat expected)
        => Assert.Equal(expected, TaskJobRegistry.DetectFormat(cron));
}

public sealed class TaskRunnerTests
{
    private static TaskRunner CreateRunner(ITaskJobRegistry registry)
        => new(registry, NullLogger<TaskRunner>.Instance);

    [Fact]
    public async Task RunAsync_Success_Records_Duration()
    {
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("ok", (_, _) => Task.FromResult((true, "done"))), "m");
        var runner = CreateRunner(registry);

        var result = await runner.RunAsync("ok", new TaskRunRequest());

        Assert.True(result.Success);
        Assert.Equal("done", result.Message);
        Assert.Equal(1, result.Attempt);
        Assert.False(result.SkippedConcurrent);
        Assert.True(result.DurationMs >= 0);
        Assert.True(result.FinishedAtUtc >= result.StartedAtUtc);
    }

    [Fact]
    public async Task RunAsync_Failure_Returns_Failed_Result()
    {
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("fail", (_, _) => Task.FromResult((false, "boom"))), "m");
        var runner = CreateRunner(registry);

        var result = await runner.RunAsync("fail", new TaskRunRequest());

        Assert.False(result.Success);
        Assert.Equal("boom", result.Message);
    }

    [Fact]
    public async Task RunAsync_Unknown_Job_Returns_Failed_Result()
    {
        var runner = CreateRunner(new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance));
        var result = await runner.RunAsync("missing", new TaskRunRequest());
        Assert.False(result.Success);
        Assert.Contains("未注册", result.Message);
    }

    [Fact]
    public async Task RunAsync_Retries_Until_Success()
    {
        var attempts = 0;
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("retry", (_, _) =>
        {
            attempts++;
            return Task.FromResult(attempts >= 3 ? (true, "recovered") : (false, "not yet"));
        }), "m");
        var runner = CreateRunner(registry);

        var result = await runner.RunAsync("retry", new TaskRunRequest(MaxRetries: 3));

        Assert.True(result.Success);
        Assert.Equal(3, result.Attempt);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task RunAsync_Timeout_Marks_Failure()
    {
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("slow", async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return (true, "never");
        }), "m");
        var runner = CreateRunner(registry);

        var result = await runner.RunAsync("slow", new TaskRunRequest(TimeoutSeconds: 5, DisallowConcurrent: false));

        Assert.False(result.Success);
        Assert.Contains("超时", result.Message);
    }

    [Fact]
    public async Task RunAsync_Concurrent_Same_Job_Skips_When_DisallowConcurrent()
    {
        var release = new TaskCompletionSource();
        var started = 0;
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("blocking", async (_, ct) =>
        {
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return (true, "ok");
        }), "m");
        var runner = CreateRunner(registry);

        var first = runner.RunAsync("blocking", new TaskRunRequest(TimeoutSeconds: 600));
        // 等第一个作业真正开始执行
        var spin = Stopwatch.StartNew();
        while (Volatile.Read(ref started) == 0 && spin.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
        var second = await runner.RunAsync("blocking", new TaskRunRequest());

        Assert.True(second.SkippedConcurrent);
        Assert.False(second.Success);
        release.SetResult();
        var firstResult = await first;
        Assert.True(firstResult.Success);
    }

    [Fact]
    public async Task RunAsync_Concurrent_Allowed_When_Not_DisallowConcurrent()
    {
        var gate = new SemaphoreSlim(0, 2);
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("parallel", async (_, ct) =>
        {
            await gate.WaitAsync(ct);
            return (true, "ok");
        }), "m");
        var runner = CreateRunner(registry);

        var t1 = runner.RunAsync("parallel", new TaskRunRequest(DisallowConcurrent: false));
        var t2 = runner.RunAsync("parallel", new TaskRunRequest(DisallowConcurrent: false));
        gate.Release(2);
        await Task.WhenAll(t1, t2);

        Assert.True(t1.Result.Success);
        Assert.True(t2.Result.Success);
        Assert.False(t2.Result.SkippedConcurrent);
    }
}

public sealed class SchedulerEngineTests
{
    private static IConfiguration BuildConfig(int scanIntervalSeconds)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SchedulingOptions.SectionName}:ScanIntervalSeconds"] = scanIntervalSeconds.ToString()
            })
            .Build();

    /// <summary>记录执行次数的作业。</summary>
    private sealed class CountingJob : ITaskJob
    {
        private int _count;
        public string Name => "engine-counting";
        public string DisplayName => "counting";
        public string Description => "test";
        public string DefaultPayload => "";
        public int Count => Volatile.Read(ref _count);
        public Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _count);
            return Task.FromResult((true, $"ran {_count}"));
        }
    }

    [Fact]
    public async Task Engine_Fires_Cron_Job_And_Advances_NextRun()
    {
        var job = new CountingJob();
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(job, "m", cron: "*/1 * * * * *"); // 每秒
        var runner = new TaskRunner(registry, NullLogger<TaskRunner>.Instance);
        var engine = new SchedulerEngine(registry, runner, BuildConfig(1),
            NullLogger<SchedulerEngine>.Instance);

        using var cts = new CancellationTokenSource();
        var hosted = engine.StartAsync(cts.Token);
        try
        {
            // 扫描间隔 1s + 秒级 cron：3 秒内至少触发 1 次
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (job.Count == 0 && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            Assert.True(job.Count >= 1, $"引擎未触发作业（count={job.Count}）");

            // 继续运行：nextRun 应推进，再次触发
            var baseline = job.Count;
            deadline = DateTime.UtcNow.AddSeconds(4);
            while (job.Count <= baseline && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            Assert.True(job.Count > baseline, "引擎未推进 nextRun");
        }
        finally
        {
            cts.Cancel();
            try { await engine.StopAsync(CancellationToken.None); } catch { /* 忽略停机异常 */ }
        }
    }

    [Fact]
    public async Task Engine_Ignores_Jobs_Without_Cron()
    {
        var job = new CountingJob();
        var registry = new TaskJobRegistry(NullLogger<TaskJobRegistry>.Instance);
        registry.Register(new FakeJob("plain", (_, _) => Task.FromResult((true, ""))), "m"); // 无 cron
        var runner = new TaskRunner(registry, NullLogger<TaskRunner>.Instance);
        var engine = new SchedulerEngine(registry, runner, BuildConfig(1),
            NullLogger<SchedulerEngine>.Instance);

        using var cts = new CancellationTokenSource();
        await engine.StartAsync(cts.Token);
        await Task.Delay(1200);
        cts.Cancel();

        Assert.Equal(0, job.Count); // 不同作业，且无 cron 注册项不会被触发
    }
}
