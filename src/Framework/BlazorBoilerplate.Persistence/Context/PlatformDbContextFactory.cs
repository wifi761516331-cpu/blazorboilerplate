using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BlazorBoilerplate.Persistence;

/// <summary>EF Core 设计时工厂：支持直接在 BlazorBoilerplate.Persistence 上运行 dotnet ef migrations add。</summary>
public sealed class PlatformDbContextFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseSqlite("Data Source=platform.design.db")
            .Options;
        return new PlatformDbContext(options);
    }
}

