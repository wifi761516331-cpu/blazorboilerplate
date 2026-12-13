namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 通用事务协调抽象（核心项目不依赖任何具体 ORM / 数据库）。
/// 具体适配器实现本接口；未注册实现时框架不提供事务保证。
/// </summary>
public interface ITransaction
{
    Task BeginAsync(CancellationToken ct = default);

    Task CommitAsync(CancellationToken ct = default);

    Task RollbackAsync(CancellationToken ct = default);
}
