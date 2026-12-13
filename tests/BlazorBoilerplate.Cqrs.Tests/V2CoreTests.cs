using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>V2.0：Notification 派发与 Aggregate 事件收集协调流程。</summary>
public class V2CoreTests
{
    public sealed record PingNotification(int Value) : INotification;

    public sealed class FirstNotificationHandler(List<string> log) : INotificationHandler<PingNotification>
    {
        public Task HandleAsync(PingNotification notification, CancellationToken ct = default)
        {
            log.Add($"first:{notification.Value}");
            return Task.CompletedTask;
        }
    }

    public sealed class SecondNotificationHandler(List<string> log, bool fail = false) : INotificationHandler<PingNotification>
    {
        public Task HandleAsync(PingNotification notification, CancellationToken ct = default)
        {
            log.Add($"second:{notification.Value}");
            if (fail)
                throw new InvalidOperationException("notification-failed");
            return Task.CompletedTask;
        }
    }

    public sealed class ThirdNotificationHandler(List<string> log) : INotificationHandler<PingNotification>
    {
        public Task HandleAsync(PingNotification notification, CancellationToken ct = default)
        {
            log.Add($"third:{notification.Value}");
            return Task.CompletedTask;
        }
    }

    public enum ChainMode { OneExtra, Always }

    public sealed record ChainEvent(int Round) : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed record CollectCommand : ICommand;

    public sealed class CollectHandler(DomainEventCollector collector, List<string> log) : ICommandHandler<CollectCommand>
    {
        public Task HandleAsync(CollectCommand command, CancellationToken ct = default)
        {
            log.Add("handler");
            collector.Add(new ChainEvent(1));
            return Task.CompletedTask;
        }
    }

    public sealed class ChainEventHandler(DomainEventCollector collector, List<string> log, ChainMode mode)
        : IDomainEventHandler<ChainEvent>
    {
        public Task HandleAsync(ChainEvent domainEvent, CancellationToken ct = default)
        {
            log.Add($"event:{domainEvent.Round}");
            if (mode == ChainMode.Always || domainEvent.Round < 2)
                collector.Add(new ChainEvent(domainEvent.Round + 1));
            return Task.CompletedTask;
        }
    }

    public sealed class RecordingTransactionManager(List<string> log) : ITransactionManager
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
            log.Add("commit");
            IsActive = false;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken ct = default)
        {
            log.Add("rollback");
            IsActive = false;
            return Task.CompletedTask;
        }
    }

    private static ServiceProvider BuildNotificationProvider(List<string> log, bool failSecond)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        services.AddSingleton(log);
        services.AddScoped<INotificationHandler<PingNotification>>(_ => new FirstNotificationHandler(log));
        services.AddScoped<INotificationHandler<PingNotification>>(_ => new SecondNotificationHandler(log, failSecond));
        services.AddScoped<INotificationHandler<PingNotification>>(_ => new ThirdNotificationHandler(log));
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildCollectorProvider(List<string> log, ChainMode mode, int maxRounds)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => options.UseTransactions = true);
        services.AddSingleton(log);
        services.AddSingleton<ITransactionManager>(new RecordingTransactionManager(log));
        services.AddSingleton<DomainEventCollector>();
        services.AddSingleton<IDomainEventCollector>(sp => sp.GetRequiredService<DomainEventCollector>());
        services.AddSingleton(new DomainEventDispatchOptions { MaxRounds = maxRounds });
        services.AddScoped<ICommandHandler<CollectCommand>, CollectHandler>();
        services.AddScoped<IDomainEventHandler<ChainEvent>>(_ => new ChainEventHandler(
            _.GetRequiredService<DomainEventCollector>(), log, mode));
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Notification_FansOutInRegistrationOrder()
    {
        var log = new List<string>();
        using var provider = BuildNotificationProvider(log, failSecond: false);
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().PublishAsync(new PingNotification(7));

        Assert.Equal(new[] { "first:7", "second:7", "third:7" }, log);
    }

    [Fact]
    public async Task Notification_FailFast_StopsFollowingHandlers()
    {
        var log = new List<string>();
        using var provider = BuildNotificationProvider(log, failSecond: true);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().PublishAsync(new PingNotification(9)));

        Assert.Equal(new[] { "first:9", "second:9" }, log);
        Assert.DoesNotContain("third:9", log);
    }

    [Fact]
    public async Task Collector_DispatchesEventsBeforeCommit()
    {
        var log = new List<string>();
        using var provider = BuildCollectorProvider(log, ChainMode.OneExtra, maxRounds: 10);
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new CollectCommand());

        Assert.Equal(new[] { "begin", "handler", "event:1", "event:2", "commit" }, log);
    }

    [Fact]
    public async Task Collector_MaxRoundsGuard_ThrowsAndRollsBack()
    {
        var log = new List<string>();
        using var provider = BuildCollectorProvider(log, ChainMode.Always, maxRounds: 3);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new CollectCommand()));

        Assert.Contains("rollback", log);
        Assert.DoesNotContain("commit", log);
        Assert.Equal(3, log.Count(x => x.StartsWith("event:", StringComparison.Ordinal)));
    }
}
