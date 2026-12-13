using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Platform.Files.Infrastructure;

public sealed class FileDbContextFactory : IDesignTimeDbContextFactory<FileDbContext>
{
    public FileDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FileDbContext>()
            .UseSqlite("Data Source=files.design.db")
            .Options;
        return new FileDbContext(options);
    }
}

