using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Platform.Localization.Infrastructure;

public sealed class LocalizationDbContextFactory : IDesignTimeDbContextFactory<LocalizationDbContext>
{
    public LocalizationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LocalizationDbContext>()
            .UseSqlite("Data Source=localization.design.db")
            .Options;
        return new LocalizationDbContext(options);
    }
}

