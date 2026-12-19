using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Module.Demo.Application;
using Module.Demo.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Module.Demo.Infrastructure;

/// <summary>
/// 示例模块独立数据库上下文（SQLite 模式对应 data/demo.db，与其他模块物理隔离）。
/// </summary>
public sealed class DemoDbContext(DbContextOptions<DemoDbContext> options, IDispatcher? dispatcher = null,
    IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IDemoDbContext
{
    public DbSet<DemoItem> Items => Set<DemoItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DemoItem>(e =>
        {
            e.ToTable("demo_items");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            e.Property(x => x.Title).HasMaxLength(100).IsRequired();
            e.Property(x => x.Category).HasMaxLength(40).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            // 组织隔离字段：查询过滤按 OrganizationId ∈ 可见集合收敛，建索引避免全表扫描。
            e.HasIndex(x => x.OrganizationId);
        });
            base.OnModelCreating(modelBuilder);
    }
}
