using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>任务书 12.4：事务 Behavior 全场景（使用可控的假事务管理器）。</summary>
public class TransactionTests
{
    public sealed record OkCommand : ICommand<int>;
    public sealed record FailCommand : ICommand<int>;
    public sealed record EventFailCommand : ICommand<int>;
    public sealed record CancelCommand : ICommand;
    public sealed record TestQuery : IQuery<int>;
    public sealed record BoomEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class FakeTransactionManager : ITransactionManager
    {
        public List<string> Log { get; } = [];
        public bool IsActive { get; private set; }
        public Exception? BeginError { get; set; }
        public Exception? CommitError { get; set; }
        public Exception? RollbackError { get; set; }
        public CancellationToken RollbackToken { get; private set; }

        public Task BeginAsync(CancellationToken ct = default)
        {
            Log.Add("begin");
            if (BeginError is not null) throw BeginError;
            IsActive = true;
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken ct = default)
        {
            Log.Add("commit");
            if (CommitError is not null) throw CommitError;
            IsActive = false;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken ct = default)
        {
            Log.Add("rollback");
            RollbackToken = ct;
            IsActive = false;
            if (RollbackError is not null) throw RollbackError;
            return Task.CompletedTask;
        }
    }

    public sealed class OkHandler : ICommandHandler<OkCommand, int>
    {
        public Task<int> HandleAsync(OkCommand command, CancellationToken ct = default) => Task.FromResult(1);
    }

    public sealed class FailHandler : ICommandHandler<FailCommand, int>
    {
        public Task<int> HandleAsync(FailCommand command, CancellationToken ct = default) =>
            throw new InvalidOperationException("biz-failed");
    }

    public sealed class EventFailHandler(IDispatcher dispatcher) : ICommandHandler<EventFailCommand, int>
    {
        public async Task<int> HandleAsync(EventFailCommand command, CancellationToken ct = default)
        {
            await dispatcher.DispatchAsync(new BoomEvent(), ct);
            return 1;
        }
    }

    public sealed class BoomEventHandler : IDomainEventHandler<BoomEvent>
    {
        public Task HandleAsync(BoomEvent domainEvent, CancellationToken ct = default) =>
            throw new InvalidOperationException("event-failed");
    }

    public sealed class CancelHandler : ICommandHandler<CancelCommand>
    {
        public Task HandleAsync(CancelCommand command, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }

    public sealed class QueryHandler : IQueryHandler<TestQuery, int>
    {
        public Task<int> HandleAsync(TestQuery query, CancellationToken ct = default) => Task.FromResult(1);
    }

    private static (ServiceProvider Provider, FakeTransactionManager Manager) BuildProvider()
    {
        var manager = new FakeTransactionManager();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        services.AddSingleton<ITransactionManager>(manager);
        services.AddScoped<ICommandHandler<OkCommand, int>, OkHandler>();
        services.AddScoped<ICommandHandler<FailCommand, int>, FailHandler>();
        services.AddScoped<ICommandHandler<EventFailCommand, int>, EventFailHandler>();
        services.AddScoped<ICommandHandler<CancelCommand>, CancelHandler>();
        services.AddScoped<IQueryHandler<TestQuery, int>, QueryHandler>();
        services.AddScoped<IDomainEventHandler<BoomEvent>, BoomEventHandler>();
        return (services.BuildServiceProvider(), manager);
    }

    private static IDispatcher Dispatcher(ServiceProvider sp, out IServiceScope scope)
    {
        scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IDispatcher>();
    }

    [Fact]
    public async Task Success_BeginsAndCommits()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await d.SendAsync<OkCommand, int>(new OkCommand());
        Assert.Equal(new[] { "begin", "commit" }, tm.Log);
        Assert.False(tm.IsActive);
    }

    [Fact]
    public async Task HandlerFailure_RollsBack_AndPropagates()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => d.SendAsync<FailCommand, int>(new FailCommand()));
        Assert.Equal("biz-failed", ex.Message);
        Assert.Equal(new[] { "begin", "rollback" }, tm.Log);
    }

    [Fact]
    public async Task DomainEventHandlerFailure_RollsBack_AndPropagates()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => d.SendAsync<EventFailCommand, int>(new EventFailCommand()));
        Assert.Equal("event-failed", ex.Message);
        Assert.Equal(new[] { "begin", "rollback" }, tm.Log);
    }

    [Fact]
    public async Task Query_DoesNotStartTransaction()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await d.QueryAsync<TestQuery, int>(new TestQuery());
        Assert.Empty(tm.Log);
    }

    [Fact]
    public async Task BeginFailure_DoesNotExecuteHandler()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        tm.BeginError = new InvalidOperationException("begin-failed");
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => d.SendAsync<OkCommand, int>(new OkCommand()));
        Assert.Equal(new[] { "begin" }, tm.Log); // 无 commit / rollback
    }

    [Fact]
    public async Task CommitFailure_DoesNotReturnSuccess()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        tm.CommitError = new InvalidOperationException("commit-failed");
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => d.SendAsync<OkCommand, int>(new OkCommand()));
        Assert.Equal(new[] { "begin", "commit", "rollback" }, tm.Log);
    }

    [Fact]
    public async Task RollbackFailure_PreservesOriginalAndRollbackExceptions()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        tm.RollbackError = new InvalidOperationException("rollback-failed");
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        var ex = await Assert.ThrowsAsync<AggregateException>(
            () => d.SendAsync<FailCommand, int>(new FailCommand()));
        Assert.Contains(ex.InnerExceptions, e => e.Message == "biz-failed");
        Assert.Contains(ex.InnerExceptions, e => e.Message == "rollback-failed");
    }

    [Fact]
    public async Task Cancellation_RollsBackWithUncancelledToken_AndPropagates()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => d.SendAsync(new CancelCommand(), cts.Token));
        Assert.Equal(new[] { "begin", "rollback" }, tm.Log);
        Assert.Equal(CancellationToken.None, tm.RollbackToken);
    }

    [Fact]
    public async Task ActiveTransaction_IsReused_NotNested()
    {
        var (sp, tm) = BuildProvider();
        using var _ = sp;
        var d = Dispatcher(sp, out var scope);
        using var __ = scope;

        await tm.BeginAsync(); // 外层事务
        await d.SendAsync<OkCommand, int>(new OkCommand());
        await tm.CommitAsync(); // 外层提交

        Assert.Equal(new[] { "begin", "commit" }, tm.Log);
    }
}
