using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>架构成熟度 P1：诊断扩展点（事件序列、异常策略、隐私边界）。</summary>
public class DiagnosticsTests
{
    public sealed record DiagCommand : ICommand;

    public sealed record DiagFailCommand : ICommand;

    public sealed record DiagEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class DiagHandler(DomainEventCollector collector) : ICommandHandler<DiagCommand>
    {
        public Task HandleAsync(DiagCommand command, CancellationToken ct = default)
        {
            collector.Add(new DiagEvent());
            return Task.CompletedTask;
        }
    }

    public sealed class DiagEventHandler : IDomainEventHandler<DiagEvent>
    {
        public Task HandleAsync(DiagEvent domainEvent, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed class DiagFailHandler : ICommandHandler<DiagFailCommand>
    {
        public Task HandleAsync(DiagFailCommand command, CancellationToken ct = default) =>
            throw new InvalidOperationException("diag-fail");
    }

    public sealed class RecordingObserver(List<CqrsDiagnosticEvent> events, Exception? throwOnEvent = null)
        : ICqrsDiagnosticsObserver
    {
        public void OnEvent(CqrsDiagnosticEvent diagnosticEvent)
        {
            events.Add(diagnosticEvent);
            if (throwOnEvent is not null)
                throw throwOnEvent;
        }
    }

    public sealed class SimpleTransactionManager : ITransactionManager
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

    private static ServiceProvider BuildProvider(
        List<CqrsDiagnosticEvent> events,
        Action<SmartCqrsOptions>? configureOptions = null,
        Exception? throwOnEvent = null,
        ObserverFailureStrategy strategy = ObserverFailureStrategy.Swallow)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseDiagnostics = true;
            options.UseRequestContext = true;
            options.UseTransactions = true;
            configureOptions?.Invoke(options);
        });
        services.AddSingleton(new CqrsDiagnosticsOptions { FailureStrategy = strategy });
        services.AddSingleton(events);
        services.AddSingleton<ICqrsDiagnosticsObserver>(new RecordingObserver(events, throwOnEvent));
        services.AddSingleton<ITransactionManager, SimpleTransactionManager>();
        services.AddSingleton<DomainEventCollector>();
        services.AddSingleton<IDomainEventCollector>(sp => sp.GetRequiredService<DomainEventCollector>());
        services.AddSingleton<IDomainEventDispatcher>(sp =>
            (IDomainEventDispatcher)sp.GetRequiredService<IDispatcher>());
        services.AddScoped<ICommandHandler<DiagCommand>, DiagHandler>();
        services.AddScoped<ICommandHandler<DiagFailCommand>, DiagFailHandler>();
        services.AddScoped<IDomainEventHandler<DiagEvent>, DiagEventHandler>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Success_PublishesStartedHandlerDispatchCommitCompleted()
    {
        var events = new List<CqrsDiagnosticEvent>();
        using var provider = BuildProvider(events);
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new DiagCommand());

        var phases = events.Select(e => e.Phase).ToArray();
        Assert.Equal(
        [
            CqrsDiagnosticPhase.RequestStarted,
            CqrsDiagnosticPhase.HandlerStarted,
            CqrsDiagnosticPhase.DomainEventDispatchStarted,
            CqrsDiagnosticPhase.TransactionCommitting,
            CqrsDiagnosticPhase.RequestCompleted
        ], phases);

        var started = events[0];
        Assert.NotEqual(Guid.Empty, started.RequestId!.Value);
        Assert.Equal(typeof(DiagCommand).FullName, started.RequestTypeName);
        Assert.Equal(0, started.Depth);

        var dispatched = events.Single(e => e.Phase == CqrsDiagnosticPhase.DomainEventDispatchStarted);
        Assert.Equal(1, dispatched.EventCount);
        Assert.Equal(1, dispatched.EventRound);

        var completed = events[^1];
        Assert.NotNull(completed.Elapsed);
        Assert.True(completed.Elapsed!.Value > TimeSpan.Zero);
        // RequestId 与 RequestStarted 一致（同一请求上下文）。
        Assert.Equal(started.RequestId, completed.RequestId);
    }

    [Fact]
    public async Task Failure_PublishesRequestFailed_WithExceptionType()
    {
        var events = new List<CqrsDiagnosticEvent>();
        using var provider = BuildProvider(events);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new DiagFailCommand()));

        var failed = events.Single(e => e.Phase == CqrsDiagnosticPhase.RequestFailed);
        Assert.Equal(typeof(InvalidOperationException).FullName, failed.ExceptionTypeName);
        Assert.DoesNotContain(events, e => e.Phase == CqrsDiagnosticPhase.RequestCompleted);
    }

    [Fact]
    public async Task ObserverThrows_SwallowStrategy_DoesNotAffectBusiness()
    {
        var events = new List<CqrsDiagnosticEvent>();
        using var provider = BuildProvider(events, throwOnEvent: new InvalidOperationException("observer-boom"));
        using var scope = provider.CreateScope();

        // 回调异常被吞掉，请求仍然成功。
        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new DiagCommand());
    }

    [Fact]
    public async Task ObserverThrows_ThrowStrategy_Propagates()
    {
        var events = new List<CqrsDiagnosticEvent>();
        using var provider = BuildProvider(events, throwOnEvent: new InvalidOperationException("observer-boom"),
            strategy: ObserverFailureStrategy.Throw);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new DiagCommand()));
    }

    [Fact]
    public void DiagnosticEvent_DoesNotCarryRequestPayload()
    {
        // 隐私边界：诊断事件类型中没有任何 Request 实例/载荷属性。
        var properties = typeof(CqrsDiagnosticEvent).GetProperties();
        Assert.DoesNotContain(properties, p => p.Name.Contains("Request") && p.PropertyType != typeof(string) && p.PropertyType != typeof(Guid?));
        Assert.DoesNotContain(properties, p => p.Name is "Payload" or "RequestBody" or "SensitiveData");
    }
}
