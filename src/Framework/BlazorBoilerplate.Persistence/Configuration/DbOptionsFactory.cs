using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Infrastructure;

namespace BlazorBoilerplate.Persistence;

/// <summary>按首装配置动态构建 DbContextOptions（多库 Provider 工厂）。</summary>
public static class DbOptionsFactory
{
    private static readonly ConcurrentDictionary<string, byte> WalInitializedPaths = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>为指定 Provider 配置 <see cref="PlatformDbContext"/> 选项。</summary>
    public static DbContextOptions<PlatformDbContext> Create(string provider, string connectionString, string? dataDirectory = null)
        => Create<PlatformDbContext>(provider, connectionString, dataDirectory);

    /// <summary>
    /// 为任意模块自有 DbContext 构建 Provider 选项（B3 起各业务模块使用独立 DbContext）。
    /// SQLite 时可用 <paramref name="sqliteFileName"/> 指定独立库文件（避免多模型共享同一文件时 EnsureCreated 跳过建表）。
    /// </summary>
    public static DbContextOptions<TContext> Create<TContext>(
        string provider, string connectionString, string? dataDirectory = null, string? sqliteFileName = null)
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        UseProvider(builder, provider, connectionString, dataDirectory, sqliteFileName);
        return builder.Options;
    }

    /// <summary>Provider 配置（泛型版，供模块 DbContext 使用）。</summary>
    public static DbContextOptionsBuilder UseProvider(
        this DbContextOptionsBuilder builder, string provider, string connectionString,
        string? dataDirectory = null, string? sqliteFileName = null)
    {
        var contextName = builder.Options.ContextType?.Name ?? "Default";
        var historyTable = $"__EFMigrationsHistory_{contextName}";

        switch (provider?.ToLowerInvariant())
        {
            case DbProviders.PostgreSql:
                builder
                    .UseNpgsql(connectionString, o =>
                    {
                        o.EnableRetryOnFailure(3);
                        o.MigrationsHistoryTable(historyTable);
                    })
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .ReplaceService<IMigrationsAssembly, ProviderFilteredMigrationsAssembly>()
                    .ReplaceService<IMigrationsSqlGenerator, NoForeignKeyNpgsqlMigrationsSqlGenerator>();
                break;

            case DbProviders.MySql:
                builder
                    .UseMySQL(connectionString, (MySQLDbContextOptionsBuilder o) =>
                    {
                        o.EnableRetryOnFailure(3);
                        o.MigrationsHistoryTable(historyTable);
                    })
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .ReplaceService<IMigrationsAssembly, ProviderFilteredMigrationsAssembly>()
                    .ReplaceService<IMigrationsSqlGenerator, NoForeignKeyMySqlMigrationsSqlGenerator>();
                break;

            case DbProviders.SqlServer:
                builder
                    .UseSqlServer(connectionString, o =>
                    {
                        o.EnableRetryOnFailure(3);
                        o.MigrationsHistoryTable(historyTable);
                    })
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .ReplaceService<IMigrationsAssembly, ProviderFilteredMigrationsAssembly>()
                    .ReplaceService<IMigrationsSqlGenerator, NoForeignKeySqlServerMigrationsSqlGenerator>();
                break;

            case DbProviders.Sqlite:
                var dbPath = Path.Combine(dataDirectory ?? "data", sqliteFileName ?? "blazorboilerplate.db");
                Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
                // WAL（持久化 PRAGMA：写不阻塞读）+ busy timeout（写写并发时排队等待而非立即抛 locked）
                EnsureSqliteWalMode(dbPath);
                builder
                    .UseSqlite($"Data Source={dbPath};Default Timeout=30")
                    .ReplaceService<IMigrationsAssembly, ProviderFilteredMigrationsAssembly>()
                    .ReplaceService<IMigrationsSqlGenerator, NoForeignKeySqliteMigrationsSqlGenerator>();
                break;

            default:
                throw new NotSupportedException($"不支持的数据库 Provider：{provider}（可用：{string.Join(", ", DbProviders.All)}）");
        }

        return builder;
    }

    /// <summary>对每个 SQLite 库文件在进程内仅执行一次持久化 WAL 模式（避免每次 CreateDbContext 打开额外连接）。</summary>
    private static void EnsureSqliteWalMode(string dbPath)
    {
        var fullPath = Path.GetFullPath(dbPath);
        if (!WalInitializedPaths.TryAdd(fullPath, 0))
            return;

        try
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={fullPath}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;";
            command.ExecuteScalar();
        }
        catch
        {
            // 库文件被占用或磁盘受限时移除标记允许下次重试，并回退到默认 journal（busy timeout 兜底）
            WalInitializedPaths.TryRemove(fullPath, out _);
        }
    }
    public static DbContextOptionsBuilder<PlatformDbContext> UsePlatformProvider(
        this DbContextOptionsBuilder<PlatformDbContext> builder, string provider, string connectionString, string? dataDirectory = null)
    {
        UseProvider(builder, provider, connectionString, dataDirectory);
        return builder;
    }

    /// <summary>真实连接测试（不依赖任何业务库，异常向上抛给调用方）。</summary>
    public static async Task TestConnectionAsync(string provider, string connectionString, CancellationToken ct = default)
    {
        // SQLite 连接串留空 = 默认本地文件，直接通过
        if (provider == DbProviders.Sqlite && string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var ctx = new PlatformDbContext(
            new DbContextOptionsBuilder<PlatformDbContext>().UsePlatformProvider(provider, connectionString).Options);
        await ctx.Database.CanConnectAsync(ct);
    }
}
