using Microsoft.EntityFrameworkCore;
using Platform.Tasks.Domain;

namespace Platform.Tasks.Application;

/// <summary>定时任务模块持久化抽象（依赖倒置：Application/Controllers 仅依赖此接口，不依赖 Infrastructure）。</summary>
public interface ITaskDbContext : IAsyncDisposable
{
    DbSet<TaskDefinition> Tasks { get; }
    DbSet<TaskRun> Runs { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
