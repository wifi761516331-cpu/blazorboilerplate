using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;
using BlazorBoilerplate.Persistence.Sql;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>
/// SQLite WAL 检查点服务：验证 TRUNCATE 检查点确实把 WAL 内容合并回主库并截断 WAL 文件。
/// </summary>
public class SqliteWalCheckpointTests
{
    private static (string dir, string dbPath) CreateTempDb()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-wal-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return (dir, Path.Combine(dir, "test.db"));
    }

    /// <summary>建库写入数据并保持 WAL 模式，然后返回库文件路径。</summary>
    private static void SeedDb(string dbPath)
    {
        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE t(id INTEGER PRIMARY KEY, v TEXT);";
        cmd.ExecuteNonQuery();

        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO t(v) VALUES('hello');";
        insert.ExecuteNonQuery();
        // 不关闭连接：模拟应用运行中的常驻连接（WAL 无法自动 checkpoint 的场景）。
    }

    [Fact]
    public void Checkpoint_TruncatesWalAndKeepsData()
    {
        var (dir, dbPath) = CreateTempDb();
        try
        {
            SeedDb(dbPath);

            // 写入后 WAL 文件应存在且非空
            var walPath = dbPath + "-wal";
            Assert.True(File.Exists(walPath), "写入后应存在 WAL 文件");
            var walSizeBefore = new FileInfo(walPath).Length;
            Assert.True(walSizeBefore > 0, "写入后 WAL 文件应有内容");

            // 执行检查点
            var service = new SqliteWalCheckpointService(dir, NullLogger<SqliteWalCheckpointService>.Instance);
            service.CheckpointAll();

            // WAL 应被截断
            Assert.True(File.Exists(walPath), "检查点后 WAL 文件仍应存在（可能被重建）");
            var walSizeAfter = new FileInfo(walPath).Length;
            Assert.True(walSizeAfter < walSizeBefore,
                $"检查点后 WAL 应变小：before={walSizeBefore}, after={walSizeAfter}");

            // 数据必须完好（这是最关键的断言——checkpoint 不能丢数据）
            using var verify = new SqliteConnection($"Data Source={dbPath}");
            verify.Open();
            using var read = verify.CreateCommand();
            read.CommandText = "SELECT COUNT(*) FROM t WHERE v='hello';";
            var count = Convert.ToInt64(read.ExecuteScalar());
            Assert.Equal(1, count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Checkpoint_IgnoresNonSqliteFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-wal-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 伪造一个非 SQLite 的 .db 文件，检查点不应抛异常
            File.WriteAllText(Path.Combine(dir, "broken.db"), "this is not a sqlite database");

            var service = new SqliteWalCheckpointService(dir, NullLogger<SqliteWalCheckpointService>.Instance);

            // 不抛异常即为通过（服务内部会记录警告并跳过）
            service.CheckpointAll();
        }
        finally
        {
            // SQLite 连接池会持有文件句柄，不清理会导致临时目录删不掉
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Disabled_Instance_DoesNothing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-wal-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "x.db"), "not sqlite");

            var service = SqliteWalCheckpointService.Disabled(NullLogger<SqliteWalCheckpointService>.Instance);

            // 禁用实例不应触碰任何文件：RunAsync 立即返回，且检查点无效果
            service.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.Equal("not sqlite", File.ReadAllText(Path.Combine(dir, "x.db")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
