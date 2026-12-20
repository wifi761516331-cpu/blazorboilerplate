using Microsoft.EntityFrameworkCore.Design;
using BlazorBoilerplate.Persistence;

namespace Module.Demo.Infrastructure;

/// <summary>EF Core 设计时工厂：通过 EF_PROVIDER=sqlite|postgresql|mysql 按数据库生成独立迁移。</summary>
public sealed class DemoDbContextFactory : IDesignTimeDbContextFactory<DemoDbContext>
{
    public DemoDbContext CreateDbContext(string[] args)
        => new(DesignTimeProviderHelper.CreateOptions<DemoDbContext>(args, "demo.design.db"));
}