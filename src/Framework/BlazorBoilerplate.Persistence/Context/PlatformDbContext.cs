using Microsoft.EntityFrameworkCore;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 平台级 DbContext（设置、首装元数据等）。B3 起各业务模块使用独立 DbContext。
/// 无外键策略（ADR-0003）：跨库一致，完整性由服务层保证。
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options), IPlatformDbContext
{
    public DbSet<PlatformSetting> Settings => Set<PlatformSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlatformSetting>(e =>
        {
            e.ToTable("Settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(200).ValueGeneratedNever();
            e.Property(x => x.Value).IsRequired();
            e.Property(x => x.UpdatedAt);
        });

        SqliteDateTimeOffsetSupport.Apply(modelBuilder, Database.IsSqlite());
    }
}
