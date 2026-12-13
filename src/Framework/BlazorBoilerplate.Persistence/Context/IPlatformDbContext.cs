using Microsoft.EntityFrameworkCore;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 平台级 DbContext 抽象（供模块 Application 层依赖倒置，避免直接引用具体 DbContext）。
/// </summary>
public interface IPlatformDbContext
{
    DbSet<PlatformSetting> Settings { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

