using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Core;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// EF Core 事务管理器：对当前 Scope 中登记的所有 DbContext 统一开启/提交/回滚事务。
/// <para>每个 DbContext 通常对应独立数据库文件，因此只保证单个库内的原子性；
/// 多库情形下不承诺跨数据库分布式事务。</para>
/// </summary>
public sealed class EfCoreTransactionManager(
    DbContextTransactionRegistry registry,
    ILogger<EfCoreTransactionManager> logger) : ITransactionManager
{
    private readonly List<IDbContextTransaction> _transactions = [];
    private bool _begun;

    public bool IsActive => _begun;

    public Task<TResult> ExecuteInStrategyAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct = default)
    {
        // PostgreSQL / MySQL / SQL Server 启用 EnableRetryOnFailure 时，
        // EF Core 要求用户显式事务必须包裹在 ExecutionStrategy.ExecuteAsync 内，否则 BeginTransactionAsync 直接抛 InvalidOperationException。
        foreach (var context in registry.Contexts)
        {
            var strategy = context.Database.CreateExecutionStrategy();
            if (strategy.RetriesOnFailure)
                return strategy.ExecuteAsync(operation, ct);
        }

        return operation(ct);
    }

    public async Task BeginAsync(CancellationToken ct = default)
    {
        if (_begun)
            throw new InvalidOperationException("当前作用域已存在活动事务，禁止重复 Begin。");

        foreach (var context in registry.Contexts)
        {
            try
            {
                _transactions.Add(await context.Database.BeginTransactionAsync(ct));
            }
            catch
            {
                // 部分 Begin 成功时回滚已开启的事务，避免悬挂事务占用连接。
                // Begin 异常优先传播，清理异常只记日志不覆盖原始失败。
                try
                {
                    await RollbackCoreAsync(CancellationToken.None);
                }
                catch (Exception cleanupEx)
                {
                    logger.LogError(cleanupEx, "开启事务失败后的清理也失败");
                }
                throw;
            }
        }

        _begun = true;
        logger.LogDebug("事务已开启，覆盖 {Count} 个 DbContext", _transactions.Count);
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        EnsureBegun(nameof(CommitAsync));
        try
        {
            foreach (var transaction in _transactions)
                await transaction.CommitAsync(ct);
        }
        finally
        {
            // Commit 失败时释放未提交事务（Dispose 会隐式回滚），避免连接泄漏。
            await DisposeCoreAsync();
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        EnsureBegun(nameof(RollbackAsync));
        await RollbackCoreAsync(ct);
    }

    private void EnsureBegun(string operation)
    {
        if (!_begun)
            throw new InvalidOperationException($"尚未开启事务，不能调用 {operation}。");
    }

    private async Task RollbackCoreAsync(CancellationToken ct)
    {
        List<Exception>? failures = null;
        try
        {
            foreach (var transaction in _transactions)
            {
                try
                {
                    await transaction.RollbackAsync(ct);
                }
                catch (Exception ex)
                {
                    // 单个失败不阻断其余事务清理，但必须保留下来交给上层聚合抛出。
                    (failures ??= []).Add(ex);
                    logger.LogWarning(ex, "单个 DbContext 事务回滚失败，继续清理其余事务");
                }
            }
        }
        finally
        {
            try
            {
                await DisposeCoreAsync();
            }
            catch (Exception ex)
            {
                (failures ??= []).Add(ex);
            }
        }

        if (failures is { Count: 1 })
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is { Count: > 1 })
            throw new AggregateException("多个事务回滚失败", failures);
    }

    private async Task DisposeCoreAsync()
    {
        foreach (var transaction in _transactions)
            await transaction.DisposeAsync();
        _transactions.Clear();
        _begun = false;
    }
}
