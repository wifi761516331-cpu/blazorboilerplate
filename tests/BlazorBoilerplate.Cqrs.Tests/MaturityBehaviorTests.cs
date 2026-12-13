using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>架构成熟度：并发安全、事务一致性、重试边界与幂等并发。</summary>
public class MaturityBehaviorTests
{
    // ---------- 并发：Transient Handler 不跨请求共享 ----------

    public sealed record ConcurrentCommand : ICommand;

    public sealed class ConcurrentHandler : ICommandHandler<ConcurrentCommand>
    {
        public static int Instances;

        public ConcurrentHandler() => Interlocked.Increment(ref Instances);

        public Task HandleAsync(ConcurrentCommand command, CancellationToken ct = default) =>
            Task.Delay(Random.Shared.Next(1, 10), ct);
    }

    [Fact]
    public async Task ConcurrentSend_EachRequest_ResolvesOwnHandler()
    {
        ConcurrentHandler.Instances = 0;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        services.AddTransient<ICommandHandler<ConcurrentCommand>, ConcurrentHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => dispatcher.SendAsync(new ConcurrentCommand())));

        Assert.Equal(10, ConcurrentHandler.Instances);
    }

    // ---------- 并发：Scoped Collector 每个 Scope 一个干净实例 ----------

    public sealed record AddEventCommand : ICommand;

    public sealed class AddEventHandler(DomainEventCollector collector) : ICommandHandler<AddEventCommand>
    {
        public Task HandleAsync(AddEventCommand command, CancellationToken ct = default)
        {
            collector.Add(new CountedEvent());
            return Task.CompletedTask;
        }
    }

    public sealed record CountedEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class CountingEventHandler(List<string> log) : IDomainEventHandler<CountedEvent>
    {
        public Task HandleAsync(CountedEvent domainEvent, CancellationToken ct = default)
        {
            lock (log) log.Add("event");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Collector_IsScoped_PerRequestCleanState()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        using var provider = services.BuildServiceProvider();
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var c1 = (DomainEventCollector)scope1.ServiceProvider.GetRequiredService<IDomainEventCollector>();
        var c2 = scope2.ServiceProvider.GetRequiredService<IDomainEventCollector>();
        var c1b = scope1.ServiceProvider.GetRequiredService<IDomainEventCollector>();

        Assert.NotSame(c1, c2);
        Assert.Same(c1, c1b); // 同一 Scope 内共享

        c1.Add(new CountedEvent());
        Assert.Empty(c2.Collect()); // 跨 Scope 不泄漏
    }

    // ---------- 一致性：提交失败必须传播并回滚 ----------

    public sealed class CommitFailureTransactionManager(List<string> log) : ITransactionManager
    {
        public bool IsActive { get; private set; }

        public Task BeginAsync(CancellationToken ct = default)
        {
            log.Add("begin");
            IsActive = true;
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken ct = default)
        {
            log.Add("commit-failed");
            IsActive = false;
            throw new InvalidOperationException("commit-failed");
        }

        public Task RollbackAsync(CancellationToken ct = default)
        {
            log.Add("rollback");
            IsActive = false;
            return Task.CompletedTask;
        }
    }

    public sealed record CommitFailureCommand : ICommand;

    public sealed class CommitFailureHandler : ICommandHandler<CommitFailureCommand>
    {
        public Task HandleAsync(CommitFailureCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task CommitFailure_Propagates_AndRollsBack()
    {
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => options.UseTransactions = true);
        services.AddSingleton<ITransactionManager>(new CommitFailureTransactionManager(log));
        services.AddSingleton(new DomainEventDispatchOptions());
        services.AddScoped<ICommandHandler<CommitFailureCommand>, CommitFailureHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new CommitFailureCommand()));

        Assert.Equal("commit-failed", ex.Message);
        Assert.Equal(["begin", "commit-failed", "rollback"], log);
    }

    // ---------- 一致性：重试使用干净的事件状态，不重复派发旧事件 ----------

    public sealed record FlakyAttemptCommand : ICommand;

    public sealed class FlakyAttemptHandler(DomainEventCollector collector)
        : ICommandHandler<FlakyAttemptCommand>
    {
        public Task HandleAsync(FlakyAttemptCommand command, CancellationToken ct = default)
        {
            collector.Add(new CountedEvent()); // 每次尝试都会收集一个事件
            return Task.CompletedTask;
        }
    }

    /// <summary>事件处理器：前 N 次失败，之后成功；统计真实调用次数。</summary>
    public sealed class FlakyEventHandler(int initialFailures, List<string> log) : IDomainEventHandler<CountedEvent>
    {
        private int _remaining = initialFailures;

        public Task HandleAsync(CountedEvent domainEvent, CancellationToken ct = default)
        {
            lock (log) log.Add("event");
            if (_remaining > 0)
            {
                _remaining--;
                throw new InvalidOperationException("event-flaky");
            }
            return Task.CompletedTask;
        }
    }

    public sealed class FixedRetryPolicy(int maxAttempts) : IRetryPolicy
    {
        public int MaxAttempts => maxAttempts;
        public bool ShouldRetry(RetryContext context) => context.Exception is InvalidOperationException;
        public TimeSpan GetDelay(RetryContext context) => TimeSpan.Zero;
    }

    [Fact]
    public async Task Retry_EachAttempt_UsesCleanEventState()
    {
        // 场景：Command Handler 始终成功并收集 1 个事件，但事件处理器前两次失败。
        // 事务回滚后重试必须清空旧事件状态，最终恰好派发成功一次、总调用 3 次。
        var eventLog = new List<string>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => { options.UseRetry = true; options.UseTransactions = true; });
        services.AddSingleton<IRetryPolicy>(new FixedRetryPolicy(3));
        services.AddSingleton<ITransactionManager>(new RecordingTransactionManagerForRetry());
        services.AddSingleton(new DomainEventDispatchOptions());
        services.AddSingleton(eventLog);
        services.AddScoped<DomainEventCollector>();
        services.AddScoped<IDomainEventCollector>(sp => sp.GetRequiredService<DomainEventCollector>());
        services.AddScoped<ICommandHandler<FlakyAttemptCommand>, FlakyAttemptHandler>();
        services.AddScoped<IDomainEventHandler<CountedEvent>>(_ =>
            new FlakyEventHandler(2, _.GetRequiredService<List<string>>()));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new FlakyAttemptCommand());

        Assert.Equal(3, eventLog.Count); // 前两次尝试事件派发失败 + 第三次成功，无重复叠加
    }

    public sealed class RecordingTransactionManagerForRetry : ITransactionManager
    {
        public bool IsActive { get; private set; }

        public Task BeginAsync(CancellationToken ct = default)
        {
            IsActive = true;
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken ct = default)
        {
            IsActive = false;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken ct = default)
        {
            IsActive = false;
            return Task.CompletedTask;
        }
    }

    // ---------- 幂等：并发占位原子性 + 相同 Key 不同内容拒绝 ----------

    public sealed record PurchaseCommand(string Sku, int Quantity) : ICommand<string>, IIdempotentRequest
    {
        public string Scope => "purchase";
        public string Key => Sku;
    }

    public sealed class AtomicIdempotencyStore : IIdempotencyStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, IdempotencyEntry> _entries = [];

        public Task<bool> TryAcquireAsync(IdempotencyEntry record, CancellationToken ct = default)
        {
            lock (_gate)
            {
                var key = $"{record.Scope}/{record.Key}";
                if (_entries.ContainsKey(key))
                    return Task.FromResult(false);
                _entries[key] = record;
                return Task.FromResult(true);
            }
        }

        public Task<IdempotencyEntry?> GetAsync(string scope, string key, CancellationToken ct = default)
        {
            lock (_gate)
                return Task.FromResult(_entries.TryGetValue($"{scope}/{key}", out var entry) ? entry : null);
        }

        public Task CompleteAsync(string scope, string key, object? result, CancellationToken ct = default)
        {
            lock (_gate)
            {
                var entry = _entries[$"{scope}/{key}"];
                entry.Status = IdempotencyStatus.Succeeded;
                entry.Result = result;
            }
            return Task.CompletedTask;
        }

        public Task FailAsync(string scope, string key, string error, CancellationToken ct = default)
        {
            lock (_gate)
            {
                var entry = _entries[$"{scope}/{key}"];
                entry.Status = IdempotencyStatus.Failed;
                entry.Error = error;
            }
            return Task.CompletedTask;
        }
    }

    public sealed class PurchaseHandler : ICommandHandler<PurchaseCommand, string>
    {
        public Task<string> HandleAsync(PurchaseCommand command, CancellationToken ct = default) =>
            Task.FromResult($"done:{command.Sku}:{command.Quantity}");
    }

    [Fact]
    public async Task Idempotent_SameKeySameContent_ConcurrentRequests_ShareResult()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => { options.UseIdempotency = true; options.UseTransactions = false; });
        services.AddSingleton<IIdempotencyStore, AtomicIdempotencyStore>();
        services.AddSingleton(new IdempotencyOptions { WaitTimeout = TimeSpan.FromSeconds(5) });
        services.AddScoped<ICommandHandler<PurchaseCommand, string>, PurchaseHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        // 相同 Key + 相同内容并发两次：一方执行，另一方复用结果。
        var results = await Task.WhenAll(
            dispatcher.SendAsync<PurchaseCommand, string>(new PurchaseCommand("sku-1", 2)),
            dispatcher.SendAsync<PurchaseCommand, string>(new PurchaseCommand("sku-1", 2)));

        Assert.All(results, r => Assert.Equal("done:sku-1:2", r));
    }

    [Fact]
    public async Task Idempotent_SameKeyDifferentContent_IsRejected()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => { options.UseIdempotency = true; options.UseTransactions = false; });
        services.AddSingleton<IIdempotencyStore, AtomicIdempotencyStore>();
        services.AddSingleton(new IdempotencyOptions { WaitTimeout = TimeSpan.FromSeconds(1) });
        services.AddScoped<ICommandHandler<PurchaseCommand, string>, PurchaseHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        await dispatcher.SendAsync<PurchaseCommand, string>(new PurchaseCommand("sku-1", 2));

        var ex = await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            dispatcher.SendAsync<PurchaseCommand, string>(new PurchaseCommand("sku-1", 5)));

        Assert.Contains("不同请求内容", ex.Message);
    }

    // ---------- 事件派发顺序稳定（多个事件 Handler 按注册顺序执行） ----------

    public sealed record SequencedEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class OrderedEventHandler(List<string> log, string tag) : IDomainEventHandler<SequencedEvent>
    {
        public Task HandleAsync(SequencedEvent domainEvent, CancellationToken ct = default)
        {
            lock (log) log.Add(tag);
            return Task.CompletedTask;
        }
    }

    public sealed record SequencedCommand : ICommand;

    public sealed class SequencedCommandHandler(IDomainEventDispatcher dispatcher)
        : ICommandHandler<SequencedCommand>
    {
        public Task HandleAsync(SequencedCommand command, CancellationToken ct = default) =>
            dispatcher.DispatchAsync(new SequencedEvent(), ct);
    }

    [Fact]
    public async Task DomainEvent_Handlers_ExecuteInRegistrationOrder()
    {
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        services.AddSingleton(log);
        services.AddScoped<IDomainEventHandler<SequencedEvent>>(_ => new OrderedEventHandler(_.GetRequiredService<List<string>>(), "first"));
        services.AddScoped<IDomainEventHandler<SequencedEvent>>(_ => new OrderedEventHandler(_.GetRequiredService<List<string>>(), "second"));
        services.AddScoped<IDomainEventHandler<SequencedEvent>>(_ => new OrderedEventHandler(_.GetRequiredService<List<string>>(), "third"));
        services.AddScoped<ICommandHandler<SequencedCommand>, SequencedCommandHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new SequencedCommand());

        Assert.Equal(["first", "second", "third"], log);
    }
}
