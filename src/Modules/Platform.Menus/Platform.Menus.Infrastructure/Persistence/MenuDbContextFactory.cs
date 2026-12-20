using Microsoft.EntityFrameworkCore.Design;
using BlazorBoilerplate.Persistence;

namespace Platform.Menus.Infrastructure;

/// <summary>EF Core 设计时工厂：通过 EF_PROVIDER=sqlite|postgresql|mysql 按数据库生成独立迁移。</summary>
public sealed class MenuDbContextFactory : IDesignTimeDbContextFactory<MenuDbContext>
{
    public MenuDbContext CreateDbContext(string[] args)
        => new(DesignTimeProviderHelper.CreateOptions<MenuDbContext>(args, "menus.design.db"));
}