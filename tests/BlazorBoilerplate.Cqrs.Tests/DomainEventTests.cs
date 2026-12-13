using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>任务书 12.3：进程内同步顺序派发、Fail-Fast、共享 Scope。</summary>
public class DomainEventTests
{
    public sealed record TestEvent(int Id) : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed record NoSubscriberEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    /// <summary>作用域标记：用于验证事件处理器与命令处理器共享 Scoped 实例。</summary>
    public sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    public sealed class FirstHandler(List<string> log, ScopeMarker marker) : IDomainEventHandler<TestEvent>
    {
        public Guid MarkerId => marker.Id;

        public Task HandleAsync(TestEvent domainEvent, CancellationToken ct = default)
        {
            log.Add($"first:{domainEvent.Id}");
            return Task.CompletedTask;
        }
    }

    public sealed class SecondHandler(List<string> log) : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken ct = default)
        {
            log.Add($"second:{domainEvent.Id}");
            return Task.CompletedTask;
        }
    }

    public sealed class FailingHandler : IDomainEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent domainEvent, CancellationToken ct = default) =>
            throw new InvalidOperationException("event-handler-failed");
    }

    private static ServiceProvider BuildProvider(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IDispatcher, Dispatcher>();
        register(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task MultipleHandlers_ExecuteSequentially_InRegistrationOrder()
    {
        var log = new List<string>();
        using var sp = BuildProvider(s =>
        {
            s.AddScoped(_ => new FirstHandler(log, new ScopeMarker()));
            s.AddScoped<IDomainEventHandler<TestEvent>>(sp => sp.GetRequiredService<FirstHandler>());
            s.AddScoped<IDomainEventHandler<TestEvent>>(_ => new SecondHandler(log));
        });
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IDispatcher>().DispatchAsync(new TestEvent(5));
        Assert.Equal(new[] { "first:5", "second:5" }, log);
    }

    [Fact]
    public async Task FirstFailure_StopsSubsequentHandlers_AndPropagates()
    {
        var log = new List<string>();
        using var sp = BuildProvider(s =>
        {
            s.AddScoped<IDomainEventHandler<TestEvent>>(_ => new FailingHandler());
            s.AddScoped<IDomainEventHandler<TestEvent>>(_ => new SecondHandler(log));
        });
        using var scope = sp.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().DispatchAsync(new TestEvent(1)));
        Assert.Empty(log); // 后续 Handler 未执行
    }

    [Fact]
    public async Task Cancellation_StopsDispatch()
    {
        var log = new List<string>();
        using var sp = BuildProvider(s =>
            s.AddScoped<IDomainEventHandler<TestEvent>>(_ => new SecondHandler(log)));
        using var scope = sp.CreateScope();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>()
                .DispatchAsync(new TestEvent(2), cts.Token));
        Assert.Empty(log);
    }

    [Fact]
    public async Task NoSubscribers_CompletesNormally()
    {
        using var sp = BuildProvider(_ => { });
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .DispatchAsync(new NoSubscriberEvent());
    }

    [Fact]
    public async Task EventHandlers_ShareScopeInstance_WithCommandHandler()
    {
        var log = new List<string>();
        using var sp = BuildProvider(s =>
        {
            s.AddScoped<ScopeMarker>();
            s.AddScoped(p => new FirstHandler(log, p.GetRequiredService<ScopeMarker>()));
            s.AddScoped<IDomainEventHandler<TestEvent>>(p => p.GetRequiredService<FirstHandler>());
        });

        using var scope1 = sp.CreateScope();
        using var scope2 = sp.CreateScope();
        var m1 = scope1.ServiceProvider.GetRequiredService<ScopeMarker>();
        var m2 = scope2.ServiceProvider.GetRequiredService<ScopeMarker>();
        Assert.NotEqual(m1.Id, m2.Id);

        await scope1.ServiceProvider.GetRequiredService<IDispatcher>().DispatchAsync(new TestEvent(9));
        Assert.Single(log);
        var scopedMarker = scope1.ServiceProvider.GetRequiredService<ScopeMarker>();
        Assert.Equal(scopedMarker.Id, scope1.ServiceProvider.GetRequiredService<FirstHandler>().MarkerId);
    }
}
