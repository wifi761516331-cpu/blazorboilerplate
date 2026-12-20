using Microsoft.EntityFrameworkCore.Design;

namespace BlazorBoilerplate.Persistence;

/// <summary>EF Core 设计时工厂：通过 EF_PROVIDER=sqlite|postgresql|mysql 按数据库生成独立迁移。</summary>
public sealed class PlatformDbContextFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
        => new(DesignTimeProviderHelper.CreateOptions<PlatformDbContext>(args, "platform.design.db"));
}