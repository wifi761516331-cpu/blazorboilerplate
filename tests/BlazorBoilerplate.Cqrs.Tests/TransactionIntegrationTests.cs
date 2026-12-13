using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Persistence;
using Xunit;

namespace BlazorBoilerplate.Cqrs.Tests;

/// <summary>
/// 任务书 12.5：真实 SQLite 上的事务一致性——Command + Domain Event Handler 的三次写入全提交或全回滚。
/// </summary>
public class TransactionIntegrationTests
{
    public sealed class TestRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class TestDbContext(
        DbContextOptions<TestDbContext> options,
        IDispatcher? dispatcher = null,
        DbContextTransactionRegistry? registry = null)
        : ModuleDbContextBase(options, dispatcher, null, registry)
    {
        public DbSet<TestRow> Rows => Set<TestRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestRow>().HasKey(x => x.Id);
            base.OnModelCreating(modelBuilder);
        }
    }

    public sealed record SeedCommand(bool FailInEvent) : ICommand<int>;

    public sealed record AddThirdEvent(bool Fail) : IDomainEvent
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class SeedHandler(TestDbContext db, IDispatcher dispatcher) : ICommandHandler<SeedCommand, int>
    {
        public async Task<int> HandleAsync(SeedCommand command, CancellationToken ct = default)
        {
            db.Rows.Add(new TestRow { Name = "a" });
            db.Rows.Add(new TestRow { Name = "b" });
            await db.SaveChangesAsync(ct);                       // 前两条写入
            await dispatcher.DispatchAsync(new AddThirdEvent(command.FailInEvent), ct);
            return 3;
        }
    }

    public sealed class AddThirdHandler(TestDbContext db) : IDomainEventHandler<AddThirdEvent>
    {
        public async Task HandleAsync(AddThirdEvent domainEvent, CancellationToken ct = default)
        {
            db.Rows.Add(new TestRow { Name = "c" });
            await db.SaveChangesAsync(ct);                       // 事件处理器写入第三条

            if (domainEvent.Fail)
                throw new InvalidOperationException("event-failed");
        }
    }

    private static async Task<(ServiceProvider Provider, string DbPath)> BuildAsync()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"sf-cqrs-tx-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs();
        services.AddSmartCqrsEntityFramework();
        services.AddScoped(sp => new TestDbContext(
            options,
            sp.GetRequiredService<IDispatcher>(),
            sp.GetRequiredService<DbContextTransactionRegistry>()));
        services.AddScoped<ICommandHandler<SeedCommand, int>, SeedHandler>();
        services.AddScoped<IDomainEventHandler<AddThirdEvent>, AddThirdHandler>();

        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureCreatedAsync();

        return (provider, dbPath);
    }

    private static async Task<int> CountRowsAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TestDbContext>().Rows.CountAsync();
    }

    private static void Cleanup(ServiceProvider provider, string dbPath)
    {
        provider.Dispose();
        foreach (var suffix in new[] { "", "-shm", "-wal" })
        {
            try { File.Delete(dbPath + suffix); }
            catch (IOException) { /* 临时文件清理失败不影响测试结论 */ }
        }
    }

    [Fact]
    public async Task CommandAndEventHandlers_AllWritesCommitted()
    {
        var (provider, dbPath) = await BuildAsync();
        try
        {
            using var scope = provider.CreateScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            var result = await dispatcher.SendAsync<SeedCommand, int>(new SeedCommand(FailInEvent: false));

            Assert.Equal(3, result);
            Assert.Equal(3, await CountRowsAsync(provider));
        }
        finally
        {
            Cleanup(provider, dbPath);
        }
    }

    [Fact]
    public async Task EventHandlerFailure_AllWritesRolledBack_NoPartialState()
    {
        var (provider, dbPath) = await BuildAsync();
        try
        {
            using var scope = provider.CreateScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => dispatcher.SendAsync<SeedCommand, int>(new SeedCommand(FailInEvent: true)));

            Assert.Equal(0, await CountRowsAsync(provider)); // 前两条也未落库
        }
        finally
        {
            Cleanup(provider, dbPath);
        }
    }
}
