using Microsoft.EntityFrameworkCore.Design;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Infrastructure;

/// <summary>EF Core 设计时工厂：通过 EF_PROVIDER=sqlite|postgresql|mysql 按数据库生成独立迁移。</summary>
public sealed class AuditDbContextFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args)
        => new(DesignTimeProviderHelper.CreateOptions<AuditDbContext>(args, "auditing.design.db"));
}