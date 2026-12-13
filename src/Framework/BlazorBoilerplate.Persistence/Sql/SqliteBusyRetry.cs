using Microsoft.Data.Sqlite;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// SQLite busy 重试（WAL 模式下的瞬时锁冲突兜底）：
/// 写写并发或读快照写升级（BUSY_SNAPSHOT）时 SQLite 立即抛 Error 5/6，不走 busy_timeout 等待；
/// 对这类瞬时冲突做短间隔应用层重试（重开快照后自然成功）。其他错误原样抛出。
/// </summary>
public static class SqliteBusyRetry
{
    /// <summary>执行可能遇到 SQLite 瞬时锁冲突的操作，最多重试 {maxAttempts} 次（200ms/400ms/600ms 退避）。</summary>
    public static async Task<T> ExecuteAsync<T>(Func<Task<T>> action, int maxAttempts = 4)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (SqliteException ex) when ((ex.SqliteErrorCode == 5 || ex.SqliteErrorCode == 6) && attempt < maxAttempts)
            {
                await Task.Delay(200 * attempt);
            }
        }
    }

    /// <summary>无返回值重载。</summary>
    public static Task ExecuteAsync(Func<Task> action, int maxAttempts = 4)
        => ExecuteAsync<object?>(async () => { await action(); return null; }, maxAttempts);
}
