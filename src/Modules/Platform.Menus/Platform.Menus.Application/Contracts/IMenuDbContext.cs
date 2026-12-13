using Microsoft.EntityFrameworkCore;
using Platform.Menus.Domain;

namespace Platform.Menus.Application;

/// <summary>菜单模块持久化抽象（Application 层依赖倒置契约）。</summary>
public interface IMenuDbContext
{
    DbSet<Menu> Menus { get; }
    DbSet<MenuItem> Items { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
