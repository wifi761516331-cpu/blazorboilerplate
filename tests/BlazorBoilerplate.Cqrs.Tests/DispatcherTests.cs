using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>任务书 12.1：Dispatcher 调度契约。</summary>
public class DispatcherTests
{
    public sealed record NoResultCommand(int Value) : ICommand;
    public sealed record WithResultCommand(int Value) : ICommand<int>;
    public sealed record TestQuery(int Value) : IQuery<int>;
    public sealed record OrphanCommand : ICommand;
    public sealed record TokenCommand : ICommand;
    public sealed record TestDomainEvent : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class NoResultHandler(List<string> log) : ICommandHandler<NoResultCommand>
    {
        public Task HandleAsync(NoResultCommand command, CancellationToken ct = default)
        {
            log.Add($"no:{command.Value}");
            return Task.CompletedTask;
        }
    }

    public sealed class WithResultHandler : ICommandHandler<WithResultCommand, int>
    {
        public Task<int> HandleAsync(WithResultCommand command, CancellationToken ct = default) =>
            Task.FromResult(command.Value * 2);
    }

    public sealed class QueryHandler : IQueryHandler<TestQuery, int>
    {
        public Task<int> HandleAsync(TestQuery query, CancellationToken ct = default) =>
            Task.FromResult(query.Value + 1);
    }

    public sealed class TokenHandler(TokenReceipt receipt) : ICommandHandler<TokenCommand>
    {
        public Task HandleAsync(TokenCommand command, CancellationToken ct = default)
        {
            receipt.Token = ct;
            return Task.CompletedTask;
        }
    }

    public sealed class TokenReceipt
    {
        public CancellationToken Token { get; set; }
    }

    private static ServiceProvider BuildProvider(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(); // 空扫描：只注册 Dispatcher + 默认 Behaviors（无事务管理器 → 直通）
        register(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task NoResultCommand_ExecutesHandler()
    {
        var log = new List<string>();
        using var sp = BuildProvider(s => s.AddScoped<ICommandHandler<NoResultCommand>>(_ => new NoResultHandler(log)));
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new NoResultCommand(7));
        Assert.Single(log);
        Assert.Equal("no:7", log[0]);
    }

    [Fact]
    public async Task WithResultCommand_ReturnsResult()
    {
        using var sp = BuildProvider(s => s.AddScoped<ICommandHandler<WithResultCommand, int>, WithResultHandler>());
        using var scope = sp.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .SendAsync<WithResultCommand, int>(new WithResultCommand(21));
        Assert.Equal(42, result);
    }

    [Fact]
    public async Task Query_ReturnsResult()
    {
        using var sp = BuildProvider(s => s.AddScoped<IQueryHandler<TestQuery, int>, QueryHandler>());
        using var scope = sp.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .QueryAsync<TestQuery, int>(new TestQuery(41));
        Assert.Equal(42, result);
    }

    [Fact]
    public async Task MissingHandler_ThrowsClearException()
    {
        using var sp = BuildProvider(_ => { });
        using var scope = sp.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        var ex = await Assert.ThrowsAsync<HandlerNotFoundException>(
            () => dispatcher.SendAsync(new OrphanCommand()));
        Assert.Contains(typeof(OrphanCommand).FullName!, ex.Message);
        Assert.Equal(typeof(ICommandHandler<OrphanCommand>), ex.HandlerType);
    }

    [Fact]
    public async Task NullRequest_IsRejected()
    {
        using var sp = BuildProvider(_ => { });
        using var scope = sp.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        await Assert.ThrowsAsync<ArgumentNullException>(() => dispatcher.SendAsync<NoResultCommand>(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => dispatcher.SendAsync<WithResultCommand, int>(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => dispatcher.QueryAsync<TestQuery, int>(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => dispatcher.DispatchAsync<TestDomainEvent>(null!));
    }

    [Fact]
    public async Task CancellationToken_IsPassedToHandler()
    {
        using var sp = BuildProvider(s =>
        {
            s.AddScoped<TokenReceipt>();
            s.AddScoped<ICommandHandler<TokenCommand>, TokenHandler>();
        });
        using var scope = sp.CreateScope();
        using var cts = new CancellationTokenSource();

        await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .SendAsync(new TokenCommand(), cts.Token);

        Assert.Equal(cts.Token, scope.ServiceProvider.GetRequiredService<TokenReceipt>().Token);
    }
}
