using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>V2.0：授权 / 缓存 / 审计 / 幂等 / 重试五项可选扩展。</summary>
public class V2ExtensionTests
{
    public sealed record GetValueQuery(int Value) : IQuery<int>;
    public sealed record PlainCommand(int Value) : ICommand;
    public sealed record OkCommand : ICommand<int>;
    public sealed record FailCommand : ICommand<int>;
    public sealed record IdempotentCommand(string Scope, string Key, int Value) : ICommand<int>, IIdempotentRequest;

    public sealed class GetValueHandler(Counter counter) : IQueryHandler<GetValueQuery, int>
    {
        public Task<int> HandleAsync(GetValueQuery query, CancellationToken ct = default)
        {
            counter.QueryCalls++;
            return Task.FromResult(query.Value * 2);
        }
    }

    public sealed class PlainHandler(Counter counter) : ICommandHandler<PlainCommand>
    {
        public Task HandleAsync(PlainCommand command, CancellationToken ct = default)
        {
            counter.PlainCalls++;
            return Task.CompletedTask;
        }
    }

    public sealed class OkHandler(Counter counter) : ICommandHandler<OkCommand, int>
    {
        public Task<int> HandleAsync(OkCommand command, CancellationToken ct = default) =>
            Task.FromResult(++counter.OkCalls);
    }

    public sealed class FailHandler : ICommandHandler<FailCommand, int>
    {
        public Task<int> HandleAsync(FailCommand command, CancellationToken ct = default) =>
            throw new InvalidOperationException("biz-failed");
    }

    public sealed class IdempotentHandler(Counter counter) : ICommandHandler<IdempotentCommand, int>
    {
        public Task<int> HandleAsync(IdempotentCommand command, CancellationToken ct = default) =>
            Task.FromResult(++counter.IdempotentCalls + command.Value);
    }

    public sealed class Counter
    {
        public int QueryCalls;
        public int PlainCalls;
        public int OkCalls;
        public int IdempotentCalls;
        public int RetryAttempts;
    }

    private sealed class TestCacheProvider : ICacheProvider
    {
        private readonly Dictionary<string, object?> _store = new();
        public int FactoryCalls;
        public int Hits;

        public async Task<T> GetOrCreateAsync<T>(
            string key,
            Func<CancellationToken, Task<T>> factory,
            TimeSpan? expiration,
            CancellationToken ct = default)
        {
            if (_store.TryGetValue(key, out var cached))
            {
                Hits++;
                return (T)cached!;
            }
            FactoryCalls++;
            var value = await factory(ct);
            _store[key] = value;
            return value;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default)
        {
            _store.Remove(key);
            return Task.CompletedTask;
        }

        public Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
        {
            foreach (var key in _store.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                _store.Remove(key);
            return Task.CompletedTask;
        }
    }

    private sealed class DenyAuthorizationService : IAuthorizationService
    {
        public int Calls;

        public Task AuthorizeAsync(object request, CancellationToken ct = default)
        {
            Calls++;
            throw new UnauthorizedAccessException();
        }
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task WriteAsync(AuditEntry entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingAuditWriter : IAuditWriter
    {
        public Task WriteAsync(AuditEntry entry, CancellationToken ct = default) =>
            throw new InvalidOperationException("audit-failed");
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly ConcurrentDictionary<string, IdempotencyEntry> _records = new(StringComparer.Ordinal);

        private static string Key(string scope, string key) => scope + "/" + key;

        public Task<bool> TryAcquireAsync(IdempotencyEntry record, CancellationToken ct = default) =>
            Task.FromResult(_records.TryAdd(Key(record.Scope, record.Key), record));

        public Task<IdempotencyEntry?> GetAsync(string scope, string key, CancellationToken ct = default) =>
            Task.FromResult(_records.TryGetValue(Key(scope, key), out var record) ? record : null);

        public Task CompleteAsync(string scope, string key, object? result, CancellationToken ct = default)
        {
            if (_records.TryGetValue(Key(scope, key), out var record))
            {
                record.Status = IdempotencyStatus.Succeeded;
                record.Result = result;
                record.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            return Task.CompletedTask;
        }

        public Task FailAsync(string scope, string key, string error, CancellationToken ct = default)
        {
            if (_records.TryGetValue(Key(scope, key), out var record))
            {
                record.Status = IdempotencyStatus.Failed;
                record.Error = error;
                record.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            return Task.CompletedTask;
        }
    }

    private sealed class TestRetryPolicy(int maxAttempts) : IRetryPolicy
    {
        public int MaxAttempts { get; } = maxAttempts;

        public bool ShouldRetry(RetryContext context) =>
            context.Exception is InvalidOperationException && !context.CancellationToken.IsCancellationRequested;

        public TimeSpan GetDelay(RetryContext context) => TimeSpan.Zero;
    }

    private sealed class CountingTransactionManager(List<string> log) : ITransactionManager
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

    private sealed class FlakyRetryHandler(Counter counter) : ICommandHandler<OkCommand, int>
    {
        public Task<int> HandleAsync(OkCommand command, CancellationToken ct = default)
        {
            counter.RetryAttempts++;
            if (counter.RetryAttempts < 3)
                throw new InvalidOperationException("transient");
            return Task.FromResult(42);
        }
    }

    [Fact]
    public async Task CachingBehavior_CachesOnlyQueries()
    {
        var counter = new Counter();
        var cache = new TestCacheProvider();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseCaching = true;
            options.UseTransactions = false;
        });
        services.AddSingleton(counter);
        services.AddSingleton<ICacheProvider>(cache);
        services.AddScoped<IQueryHandler<GetValueQuery, int>, GetValueHandler>();
        services.AddScoped<ICommandHandler<PlainCommand>, PlainHandler>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Assert.Equal(10, await dispatcher.QueryAsync<GetValueQuery, int>(new GetValueQuery(5)));
        Assert.Equal(10, await dispatcher.QueryAsync<GetValueQuery, int>(new GetValueQuery(5)));
        Assert.Equal(1, counter.QueryCalls);
        Assert.Equal(1, cache.FactoryCalls);
        Assert.Equal(1, cache.Hits);

        await dispatcher.SendAsync(new PlainCommand(1));
        await dispatcher.SendAsync(new PlainCommand(1));
        Assert.Equal(2, counter.PlainCalls);
        Assert.Equal(1, cache.FactoryCalls);
    }

    [Fact]
    public async Task AuthorizationBehavior_BeforeCache_DoesNotBypassPermission()
    {
        var counter = new Counter();
        var cache = new TestCacheProvider();
        var authorization = new DenyAuthorizationService();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseAuthorization = true;
            options.UseCaching = true;
            options.UseTransactions = false;
        });
        services.AddSingleton(counter);
        services.AddSingleton(cache);
        services.AddSingleton<IAuthorizationService>(authorization);
        services.AddSingleton<ICacheProvider>(cache);
        services.AddScoped<IQueryHandler<GetValueQuery, int>, GetValueHandler>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().QueryAsync<GetValueQuery, int>(new GetValueQuery(1)));

        Assert.Equal(1, authorization.Calls);
        Assert.Equal(0, counter.QueryCalls);
        Assert.Equal(0, cache.FactoryCalls);
    }

    [Fact]
    public async Task AuditBehavior_RecordsSuccessAndFailure()
    {
        var counter = new Counter();
        var writer = new RecordingAuditWriter();
        var services = BuildExtensionProvider(false, options => options.UseAuditing = true, s =>
        {
            s.AddSingleton(counter);
            s.AddSingleton<IAuditWriter>(writer);
            s.AddScoped<ICommandHandler<OkCommand, int>, OkHandler>();
            s.AddScoped<ICommandHandler<FailCommand, int>, FailHandler>();
        });

        using var provider = services;
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        await dispatcher.SendAsync<OkCommand, int>(new OkCommand());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            dispatcher.SendAsync<FailCommand, int>(new FailCommand()));

        Assert.Equal(2, writer.Entries.Count);
        Assert.True(writer.Entries[0].Succeeded);
        Assert.False(writer.Entries[1].Succeeded);
        Assert.Equal(typeof(InvalidOperationException).FullName, writer.Entries[1].ExceptionType);
    }

    [Fact]
    public async Task AuditBehavior_WriterFailure_ThrowsByDefault()
    {
        var services = BuildExtensionProvider(false, options => options.UseAuditing = true, s =>
        {
            s.AddSingleton<IAuditWriter, ThrowingAuditWriter>();
            s.AddScoped<ICommandHandler<OkCommand, int>, OkHandler>();
            s.AddSingleton(new Counter());
        });

        using var provider = services;
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync<OkCommand, int>(new OkCommand()));
    }

    [Fact]
    public async Task IdempotencyBehavior_DuplicateReturnsOriginalResult()
    {
        var counter = new Counter();
        var services = BuildIdempotencyProvider(counter);
        using var provider = services;
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var command = new IdempotentCommand("client-a", "create-1", 10);

        Assert.Equal(11, await dispatcher.SendAsync<IdempotentCommand, int>(command));
        Assert.Equal(11, await dispatcher.SendAsync<IdempotentCommand, int>(command));
        Assert.Equal(1, counter.IdempotentCalls);
    }

    [Fact]
    public async Task IdempotencyBehavior_SameKeyDifferentHash_Rejected()
    {
        var counter = new Counter();
        var services = BuildIdempotencyProvider(counter);
        using var provider = services;
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        await dispatcher.SendAsync<IdempotentCommand, int>(new IdempotentCommand("client-b", "create-2", 10));
        await Assert.ThrowsAsync<IdempotencyConflictException>(() =>
            dispatcher.SendAsync<IdempotentCommand, int>(new IdempotentCommand("client-b", "create-2", 99)));
        Assert.Equal(1, counter.IdempotentCalls);
    }

    [Fact]
    public async Task IdempotencyBehavior_ConcurrentRequests_ExecuteOnce()
    {
        var counter = new Counter();
        var services = BuildIdempotencyProvider(counter);
        using var provider = services;
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var key = "concurrent-" + Guid.NewGuid().ToString("N");

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => dispatcher.SendAsync<IdempotentCommand, int>(new IdempotentCommand("client-c", key, 5)))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, value => Assert.Equal(6, value));
        Assert.Equal(1, counter.IdempotentCalls);
    }

    [Fact]
    public async Task RetryBehavior_UsesFreshTransactionPerAttempt()
    {
        var counter = new Counter();
        var log = new List<string>();
        var services = BuildExtensionProvider(true, options =>
        {
            options.UseRetry = true;
        }, s =>
        {
            s.AddSingleton(counter);
            s.AddSingleton<IRetryPolicy>(new TestRetryPolicy(3));
            s.AddSingleton<ITransactionManager>(new CountingTransactionManager(log));
            s.AddScoped<ICommandHandler<OkCommand, int>, FlakyRetryHandler>();
        });

        using var provider = services;
        using var scope = provider.CreateScope();

        Assert.Equal(42, await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .SendAsync<OkCommand, int>(new OkCommand()));
        Assert.Equal(3, counter.RetryAttempts);
        Assert.Equal(new[] { "begin", "rollback", "begin", "rollback", "begin", "commit" }, log);
    }

    [Fact]
    public async Task RetryBehavior_RespectsCancellation()
    {
        var counter = new Counter();
        var services = BuildExtensionProvider(false, options =>
        {
            options.UseRetry = true;
        }, s =>
        {
            s.AddSingleton(counter);
            s.AddSingleton<IRetryPolicy>(new TestRetryPolicy(3));
            s.AddScoped<ICommandHandler<OkCommand, int>, FlakyRetryHandler>();
        });

        using var provider = services;
        using var scope = provider.CreateScope();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync<OkCommand, int>(new OkCommand(), cts.Token));
        Assert.Equal(0, counter.RetryAttempts);
    }

    private static ServiceProvider BuildExtensionProvider(
        bool useTransactions,
        Action<SmartCqrsOptions> configure,
        Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            configure(options);
            options.UseTransactions = useTransactions;
        });
        register(services);
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildIdempotencyProvider(Counter counter)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseIdempotency = true;
            options.UseTransactions = false;
        });
        services.AddSingleton(counter);
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddScoped<ICommandHandler<IdempotentCommand, int>, IdempotentHandler>();
        return services.BuildServiceProvider();
    }
}
