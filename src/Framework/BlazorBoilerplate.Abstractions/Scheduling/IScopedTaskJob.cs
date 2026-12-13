namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 需要独立 DI 作用域（如 EF Core DbContext / Scoped 服务）的定时作业扩展接口。
/// 由 <see cref="ITaskRunner"/> 在每次执行前自动创建 <c>AsyncServiceScope</c> 并在结束后释放。
/// </summary>
public interface IScopedTaskJob : ITaskJob
{
    Task<(bool Success, string Message)> ExecuteAsync(IServiceProvider scopedServices, string? payload, CancellationToken ct = default);
}

