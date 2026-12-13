namespace BlazorBoilerplate.Core;

/// <summary>
/// 标记命令不由外层 <see cref="TransactionBehavior{TRequest, TResult}"/> 开启环境事务。
/// 适用于包含长耗时外部 I/O 或内部会独立开库写入的编排命令（如手动触发定时作业），
/// 避免长事务长时间占锁或在 SQLite 单写锁下引发自死锁。
/// </summary>
public interface INonTransactionalCommand;

