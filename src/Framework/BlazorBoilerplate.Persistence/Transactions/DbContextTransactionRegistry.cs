using Microsoft.EntityFrameworkCore;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 作用域内 DbContext 登记器。
/// <para>Command Scope 中每一个被解析（注入到 Handler）的模块 DbContext 都会在构造时自动登记，
/// <see cref="BlazorBoilerplate.Core.ITransactionManager"/> 据此对其统一开启/提交/回滚事务。</para>
/// <para>后台任务通过 <c>Func&lt;TContext&gt;</c> 工厂创建的瞬时 DbContext 不进入 Scope，故不会被登记。</para>
/// </summary>
public sealed class DbContextTransactionRegistry
{
    private readonly List<DbContext> _contexts = [];

    /// <summary>当前 Scope 内已登记的数据库上下文（按解析顺序）。</summary>
    public IReadOnlyList<DbContext> Contexts => _contexts;

    /// <summary>登记上下文（同一实例重复登记无副作用）。</summary>
    public void Register(DbContext context)
    {
        if (!_contexts.Contains(context))
            _contexts.Add(context);
    }
}
