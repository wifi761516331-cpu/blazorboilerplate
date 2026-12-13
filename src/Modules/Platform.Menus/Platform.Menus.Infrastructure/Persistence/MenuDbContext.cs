using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Menus.Application;
using Platform.Menus.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Menus.Infrastructure;

/// <summary>
/// 菜单模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 menus.db；直接映射领域聚合 Menu 与 MenuItem，菜单项按所属菜单、父项、同级排序建索引。
/// </summary>
public sealed class MenuDbContext(DbContextOptions<MenuDbContext> options, IDispatcher? dispatcher = null,
    IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IMenuDbContext
{
    public DbSet<Menu> Menus => Set<Menu>();
    public DbSet<MenuItem> Items => Set<MenuItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Menu>(e =>
        {
            e.ToTable("Menus");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Property(x => x.SystemName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Template).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.SystemName).IsUnique().HasFilter("[IsDeleted] = 0");
            e.HasIndex(x => x.Published);
            e.HasMany(x => x.Items)
                .WithOne()
                .HasForeignKey(x => x.MenuId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<MenuItem>(e =>
        {
            e.ToTable("MenuItems");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.LinkType).HasConversion<int>();
            e.Property(x => x.LinkTarget).HasMaxLength(500).IsRequired();
            e.Property(x => x.Icon).HasMaxLength(100).IsRequired();
            e.Property(x => x.SystemName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Permission).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.MenuId);
            e.HasIndex(x => x.ParentItemId);
            e.HasIndex(x => x.DisplayOrder);
            e.HasIndex(x => x.SystemName);
        });
            base.OnModelCreating(modelBuilder);
    }
}
