using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Auditing.Application;
using Platform.Auditing.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Infrastructure;

/// <summary>
/// 审计模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 auditing.db；审计表按时间高频查询建索引。
/// </summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options, IDispatcher? dispatcher = null,
    IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IAuditDbContext
{
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(50).IsRequired();
            e.Property(x => x.Entity).HasMaxLength(100).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Actor).HasMaxLength(200).IsRequired();
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.Detail).HasMaxLength(1000);
            e.Property(x => x.Method).HasMaxLength(10);
            e.Property(x => x.UserAgent).HasMaxLength(300);
            e.Property(x => x.QueryString).HasMaxLength(500);
            e.Property(x => x.RequestBody).HasMaxLength(4100);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.Actor);
        });
            base.OnModelCreating(modelBuilder);
    }
}
