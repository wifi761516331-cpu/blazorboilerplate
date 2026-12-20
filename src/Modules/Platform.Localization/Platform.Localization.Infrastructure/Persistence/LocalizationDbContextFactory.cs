using Microsoft.EntityFrameworkCore.Design;
using BlazorBoilerplate.Persistence;

namespace Platform.Localization.Infrastructure;

/// <summary>EF Core 设计时工厂：通过 EF_PROVIDER=sqlite|postgresql|mysql 按数据库生成独立迁移。</summary>
public sealed class LocalizationDbContextFactory : IDesignTimeDbContextFactory<LocalizationDbContext>
{
    public LocalizationDbContext CreateDbContext(string[] args)
        => new(DesignTimeProviderHelper.CreateOptions<LocalizationDbContext>(args, "localization.design.db"));
}