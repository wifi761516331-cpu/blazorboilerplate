using Microsoft.EntityFrameworkCore;
using Platform.Projects.Domain;

namespace Platform.Projects.Application;

/// <summary>项目模块持久化抽象（依赖倒置：Application/Controllers 仅依赖此接口）。</summary>
public interface IProjectsDbContext
{
    DbSet<SkillItem> Skills { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
