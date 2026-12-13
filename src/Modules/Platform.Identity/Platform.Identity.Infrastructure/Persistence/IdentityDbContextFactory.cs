using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Platform.Identity.Infrastructure;

/// <summary>EF Core 设计时工厂：支持直接在 Platform.Identity 项目上运行 dotnet ef migrations add。</summary>
public sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite("Data Source=identity.design.db")
            .Options;
        return new IdentityDbContext(options);
    }
}

