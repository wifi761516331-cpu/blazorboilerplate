namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 事务边界抽象（核心项目不依赖任何具体 ORM）。
/// 实现由基础设施层提供，并通过 Scoped 生命周期与 Command Handler 共享工作单元。
/// </summary>
/// <remarks>
/// 生命周期约定：
/// <list type="bullet">
/// <item><see cref="BeginAsync"/>：仅允许在 <see cref="IsActive"/> 为 false 时调用；重复 Begin 必须明确失败，不得静默嵌套。</item>
/// <item><see cref="CommitAsync"/>：失败时抛出异常，调用方不得视为成功。</item>
/// <item><see cref="RollbackAsync"/>：调用方会传入 <see cref="CancellationToken.None"/>，确保原 Token 已取消时仍能清理。</item>
/// <item>事务对象的 Dispose 由实现负责（Commit/Rollback 之后）。</item>
/// </list>
/// </remarks>
public interface ITransactionManager : ITransaction
{
    /// <summary>当前 Scope 内是否存在活动事务。</summary>
    bool IsActive { get; }

    /// <summary>开启事务。</summary>
    new Task BeginAsync(CancellationToken ct = default);

    /// <summary>提交事务。</summary>
    new Task CommitAsync(CancellationToken ct = default);

    /// <summary>回滚事务。</summary>
    new Task RollbackAsync(CancellationToken ct = default);
}
