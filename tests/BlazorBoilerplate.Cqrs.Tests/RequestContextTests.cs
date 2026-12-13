using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>架构成熟度 P1：请求执行上下文（AsyncLocal 流动与嵌套语义）。</summary>
public class RequestContextTests
{
    public sealed record OuterCommand : ICommand;

    public sealed record InnerCommand : ICommand;

    public sealed record NoContextCommand : ICommand;

    public sealed class NestedHandler(IDispatcher dispatcher, List<RequestContext> captured)
        : ICommandHandler<OuterCommand>
    {
        public async Task HandleAsync(OuterCommand command, CancellationToken ct = default)
        {
            captured.Add(RequestContext.Current!);
            await dispatcher.SendAsync(new InnerCommand(), ct);
        }
    }

    public sealed class InnerHandler(List<RequestContext> captured) : ICommandHandler<InnerCommand>
    {
        public Task HandleAsync(InnerCommand command, CancellationToken ct = default)
        {
            captured.Add(RequestContext.Current!);
            return Task.CompletedTask;
        }
    }

    public sealed class CaptureHandler(List<RequestContext> captured) : ICommandHandler<NoContextCommand>
    {
        public Task HandleAsync(NoContextCommand command, CancellationToken ct = default)
        {
            captured.Add(RequestContext.Current!);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task NestedSend_ChildContext_InheritsRequestAndChain()
    {
        var captured = new List<RequestContext>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => { options.UseRequestContext = true; options.UseTransactions = false; });
        services.AddSingleton(captured);
        services.AddScoped<ICommandHandler<OuterCommand>, NestedHandler>();
        services.AddScoped<ICommandHandler<InnerCommand>, InnerHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new OuterCommand());

        Assert.Equal(2, captured.Count);
        var outer = captured[0];
        var inner = captured[1];

        Assert.Equal(0, outer.Depth);
        Assert.True(outer.IsRoot);
        Assert.Null(outer.Parent);
        Assert.NotEqual(Guid.Empty, outer.RequestId);

        Assert.Equal(1, inner.Depth);
        Assert.False(inner.IsRoot);
        Assert.Same(outer, inner.Parent);
        Assert.Equal(outer.RequestId, inner.RequestId);
        Assert.Equal(outer.CorrelationId, inner.CorrelationId);
    }

    [Fact]
    public async Task Context_IsRestored_AfterRequestCompletes()
    {
        var captured = new List<RequestContext>();
        var services = BuildContextServices(captured);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new NoContextCommand());

        Assert.Null(RequestContext.Current);
        Assert.Single(captured);
    }

    [Fact]
    public async Task ConcurrentRequests_HaveIndependentContexts()
    {
        var captured = new List<RequestContext>();
        var services = BuildContextServices(captured);
        using var provider = services.BuildServiceProvider();

        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new NoContextCommand());
        });
        await Task.WhenAll(tasks);

        var ids = captured.Select(c => c.RequestId).ToHashSet();
        Assert.Equal(8, captured.Count);
        Assert.Equal(8, ids.Count); // 每个并发请求独立 RequestId
    }

    [Fact]
    public async Task Disabled_Extension_CurrentStaysNull()
    {
        var captured = new List<RequestContext>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => options.UseTransactions = false);
        services.AddSingleton(captured);
        services.AddScoped<ICommandHandler<NoContextCommand>, CaptureHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new NoContextCommand());

        Assert.Single(captured);
        Assert.Null(captured[0]); // 未启用时 Handler 内看不到上下文
    }

    [Fact]
    public void ChildTagWrite_DoesNotAffectParent()
    {
        var parent = RequestContext.CreateRoot(typeof(NoContextCommand));
        parent.SetTag("parent", 1);

        var child = RequestContext.CreateChild(typeof(InnerCommand), parent);
        child.SetTag("child", 2);

        Assert.Equal(1, parent.Tags["parent"]);
        Assert.False(parent.Tags.ContainsKey("child"));
        Assert.Equal(2, child.Tags["child"]);
        Assert.Equal(1, child.Tags["parent"]);
    }

    [Fact]
    public async Task CorrelationIdProvider_IsUsedForRootContext()
    {
        var captured = new List<RequestContext>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseRequestContext = true;
            options.UseTransactions = false;
        });
        services.AddSingleton(new RequestContextOptions
        {
            CorrelationIdProvider = () => "trace-42"
        });
        services.AddSingleton(captured);
        services.AddScoped<ICommandHandler<NoContextCommand>, CaptureHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new NoContextCommand());

        Assert.Equal("trace-42", captured[0].CorrelationId);
    }

    private static IServiceCollection BuildContextServices(List<RequestContext> captured)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options => { options.UseRequestContext = true; options.UseTransactions = false; });
        services.AddSingleton(captured);
        services.AddScoped<ICommandHandler<NoContextCommand>, CaptureHandler>();
        return services;
    }
}
