using Microsoft.EntityFrameworkCore;
using Module.Demo.Domain;

namespace Module.Demo.Application;

/// <summary>示例模块持久化抽象（Application 层依赖倒置契约）。</summary>
public interface IDemoDbContext
{
    DbSet<DemoItem> Items { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
