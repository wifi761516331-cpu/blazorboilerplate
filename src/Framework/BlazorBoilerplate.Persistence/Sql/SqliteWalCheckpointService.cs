using System.Data.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Persistence.Sql;

/// <summary>
/// SQLite WAL 检查点后台服务：定期对数据目录下的所有 SQLite 库执行
/// <c>PRAGMA wal_checkpoint(TRUNCATE)</c>，把 WAL 日志合并回主库并截断。
///
/// 背景：SQLite 的 WAL 只在「最后一个连接关闭」或「WAL 超过阈值」时才自动 checkpoint。
/// 本框架各模块长期持有独立 SQLite 连接（连接池常驻），因此 WAL 文件会持续膨胀——
/// 实测 tasks.db 主库仅 4KB 而 tasks.db-wal 已达 1.7MB，长期运行会持续增长。
/// 显式 TRUNCATE 检查点可把 WAL 归零，同时回收磁盘空间。
///
/// 幂等且容错：单个库失败（被占用 / 磁盘受限 / 非 SQLite 文件）只记录日志并跳过，
/// 不影响其它库，也不中断后台循环。
/// </summary>
public sealed class SqliteWalCheckpointService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(1);

    /// <summary>等待多久后执行第一次检查点（避开启动高峰，让应用先完成初始化）。</summary>
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);

    private readonly string _dataDirectory;
    private readonly ILogger<SqliteWalCheckpointService> _logger;
    private readonly TimeSpan _interval;
    private readonly bool _enabled;

    public SqliteWalCheckpointService(
        string dataDirectory,
        ILogger<SqliteWalCheckpointService> logger,
        TimeSpan? interval = null)
    {
        _dataDirectory = dataDirectory;
        _logger = logger;
        _interval = interval ?? DefaultInterval;
        _enabled = true;
    }

    private SqliteWalCheckpointService(ILogger<SqliteWalCheckpointService> logger)
    {
        _dataDirectory = string.Empty;
        _logger = logger;
        _interval = DefaultInterval;
        _enabled = false;
    }

    /// <summary>创建禁用实例（非 SQLite Provider 场景）：后台循环立即退出，不触碰任何文件。</summary>
    public static SqliteWalCheckpointService Disabled(ILogger<SqliteWalCheckpointService> logger) => new(logger);

    /// <summary>执行循环：等待 → 周期检查点 → 直到宿主停止。</summary>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
            return;

        // 启动后先等待一段时间，避免与模块启动迁移争抢磁盘与连接。
        try
        {
            await Task.Delay(InitialDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(_interval);
        do
        {
            try
            {
                CheckpointAll();
            }
            catch (Exception ex)
            {
                // 后台循环必须吞掉异常，否则整个 HostedService 会静默停止。
                _logger.LogError(ex, "SQLite WAL 检查点执行失败");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>
    /// 对数据目录下所有 SQLite 库执行一次 WAL 检查点，返回成功处理的库文件数。
    /// 公开以便宿主在需要时（如停机前）手动触发一次。
    /// </summary>
    public int CheckpointAll()
    {
        if (string.IsNullOrWhiteSpace(_dataDirectory) || !Directory.Exists(_dataDirectory))
            return 0;

        var processed = 0;
        foreach (var dbPath in Directory.EnumerateFiles(_dataDirectory, "*.db", SearchOption.TopDirectoryOnly))
        {
            if (Checkpoint(dbPath))
                processed++;
        }

        if (processed > 0)
            _logger.LogInformation("SQLite WAL 检查点完成，共处理 {Count} 个库文件", processed);
        return processed;
    }

    /// <summary>对单个库文件执行 TRUNCATE 检查点；失败返回 false（不影响其它库）。</summary>
    private bool Checkpoint(string dbPath)
    {
        try
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
            connection.Open();

            using var command = connection.CreateCommand();
            // TRUNCATE：合并 WAL 内容到主库并将 WAL 文件截断为零大小。
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            var result = command.ExecuteScalar();

            // 返回值格式：busy | logPages | checkpointedPages
            // busy != 0 表示有活跃读者未完成检查点，下次周期会重试。
            if (result is not null && int.TryParse(result.ToString(), out var busy) && busy != 0)
            {
                _logger.LogDebug("库 {Db} 存在活跃读者，本轮跳过截断", Path.GetFileName(dbPath));
                return false;
            }

            _logger.LogDebug("库 {Db} WAL 检查点完成", Path.GetFileName(dbPath));
            return true;
        }
        catch (Exception ex)
        {
            // 库被占用 / 磁盘受限 / 非 SQLite 格式：跳过即可，不该让后台服务中断。
            _logger.LogWarning(ex, "库 {Db} WAL 检查点失败，跳过", Path.GetFileName(dbPath));
            return false;
        }
    }
}
