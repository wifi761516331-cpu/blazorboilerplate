using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Module.Demo.Infrastructure;

public sealed class DemoDbContextFactory : IDesignTimeDbContextFactory<DemoDbContext>
{
    public DemoDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DemoDbContext>()
            .UseSqlite("Data Source=demo.design.db")
            .Options;
        return new DemoDbContext(options);
    }
}

