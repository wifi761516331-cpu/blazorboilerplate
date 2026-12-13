using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>任务书 12.2：Pipeline 顺序、最外层、短路与异常传播。</summary>
public class PipelineTests
{
    public sealed record TestCommand : ICommand<bool>;
    public sealed record TestQuery : IQuery<int>;

    public sealed class TestHandler(List<string> log) : ICommandHandler<TestCommand, bool>
    {
        public Task<bool> HandleAsync(TestCommand command, CancellationToken ct = default)
        {
            log.Add("handler");
            return Task.FromResult(true);
        }
    }

    public sealed class QueryHandler(List<string> log) : IQueryHandler<TestQuery, int>
    {
        public Task<int> HandleAsync(TestQuery query, CancellationToken ct = default)
        {
            log.Add("query-handler");
            return Task.FromResult(1);
        }
    }

    public sealed class OuterBehavior(List<string> log) : IPipelineBehavior<TestCommand, bool>
    {
        public async Task<bool> InvokeAsync(TestCommand request, PipelineDelegate<bool> next, CancellationToken ct)
        {
            log.Add("A-in");
            var result = await next(ct);
            log.Add("A-out");
            return result;
        }
    }

    public sealed class InnerBehavior(List<string> log) : IPipelineBehavior<TestCommand, bool>
    {
        public async Task<bool> InvokeAsync(TestCommand request, PipelineDelegate<bool> next, CancellationToken ct)
        {
            log.Add("B-in");
            var result = await next(ct);
            log.Add("B-out");
            return result;
        }
    }

    public sealed class ShortCircuitBehavior(List<string> log) : IPipelineBehavior<TestCommand, bool>
    {
        public Task<bool> InvokeAsync(TestCommand request, PipelineDelegate<bool> next, CancellationToken ct)
        {
            log.Add("short");
            return Task.FromResult(false); // 不调用 next
        }
    }

    public sealed class ThrowingBehavior : IPipelineBehavior<TestCommand, bool>
    {
        public Task<bool> InvokeAsync(TestCommand request, PipelineDelegate<bool> next, CancellationToken ct) =>
            throw new InvalidOperationException("behavior-failed");
    }

    public sealed class ThrowingHandler : ICommandHandler<TestCommand, bool>
    {
        public Task<bool> HandleAsync(TestCommand command, CancellationToken ct = default) =>
            throw new InvalidOperationException("handler-failed");
    }

    public sealed class QueryBehavior(List<string> log) : IPipelineBehavior<TestQuery, int>
    {
        public async Task<int> InvokeAsync(TestQuery request, PipelineDelegate<int> next, CancellationToken ct)
        {
            log.Add("query-behavior");
            return await next(ct);
        }
    }

    private static ServiceProvider BuildProvider(List<string> log, bool throwingHandler = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<ICommandHandler<TestCommand, bool>>(_ =>
            throwingHandler ? new ThrowingHandler() : new TestHandler(log));
        services.AddScoped<IQueryHandler<TestQuery, int>>(_ => new QueryHandler(log));
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Behaviors_ExecuteInRegistrationOrder_FirstIsOutermost()
    {
        var log = new List<string>();
        using var provider = BuildWithBehaviors(log, [
            _ => new OuterBehavior(log),
            _ => new InnerBehavior(log)
        ]);
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .SendAsync<TestCommand, bool>(new TestCommand());

        Assert.Equal(new[] { "A-in", "B-in", "handler", "B-out", "A-out" }, log);
    }

    private static ServiceProvider BuildWithBehaviors(List<string> log,
        IReadOnlyList<Func<IServiceProvider, IPipelineBehavior<TestCommand, bool>>> behaviors)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<ICommandHandler<TestCommand, bool>>(_ => new TestHandler(log));
        services.AddScoped<IQueryHandler<TestQuery, int>>(_ => new QueryHandler(log));
        foreach (var factory in behaviors)
            services.AddScoped(typeof(IPipelineBehavior<TestCommand, bool>),
                sp => (object)factory(sp));
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Behavior_CanShortCircuit_WithoutCallingHandler()
    {
        var log = new List<string>();
        using var provider = BuildWithBehaviors(log, [_ => new ShortCircuitBehavior(log)]);
        using var scope = provider.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .SendAsync<TestCommand, bool>(new TestCommand());

        Assert.False(result);
        Assert.Equal(new[] { "short" }, log);
    }

    [Fact]
    public async Task BehaviorException_Propagates()
    {
        var log = new List<string>();
        using var provider = BuildWithBehaviors(log, [_ => new ThrowingBehavior()]);
        using var scope = provider.CreateScope();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync<TestCommand, bool>(new TestCommand()));
    }

    [Fact]
    public async Task QueryBehaviors_AreResolvedAndExecuted()
    {
        var log = new List<string>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<IQueryHandler<TestQuery, int>>(_ => new QueryHandler(log));
        services.AddTransient<IPipelineBehavior<TestQuery, int>>(_ => new QueryBehavior(log));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().QueryAsync<TestQuery, int>(new TestQuery());

        Assert.Equal(new[] { "query-behavior", "query-handler" }, log);
    }
}
