using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Notifications.Application;
using Platform.Notifications.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Notifications.Infrastructure;

/// <summary>
/// 通知模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 notifications.db；通知按时间、已读状态建索引。
/// </summary>
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options, IDispatcher? dispatcher = null, IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), INotificationDbContext
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationChannel> Channels => Set<NotificationChannel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>(e =>
        {
            e.ToTable("Notifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Content).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Level).HasConversion<int>();
            e.Property(x => x.Channel).HasMaxLength(50);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.IsRead);
        });

        modelBuilder.Entity<NotificationChannel>(e =>
        {
            e.ToTable("NotificationChannels");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Type).HasConversion<int>();
            e.Property(x => x.Target).HasMaxLength(500).IsRequired();
            e.HasIndex(x => x.Type);
        });
            base.OnModelCreating(modelBuilder);
    }
}
