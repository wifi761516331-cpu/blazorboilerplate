using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Tasks.Application;
using Platform.Tasks.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Infrastructure;

/// <summary>
/// 定时任务模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 tasks.db；任务按下次执行时间、历史按开始时间建索引。
/// </summary>
public sealed class TaskDbContext(DbContextOptions<TaskDbContext> options, IDispatcher? dispatcher = null, IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), ITaskDbContext
{
    public DbSet<TaskDefinition> Tasks => Set<TaskDefinition>();
    public DbSet<TaskRun> Runs => Set<TaskRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaskDefinition>(e =>
        {
            e.ToTable("Tasks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500).HasDefaultValue("");
            e.Property(x => x.JobName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Cron).HasMaxLength(50).IsRequired();
            e.Property(x => x.Payload).HasMaxLength(4000).HasDefaultValue("");
            e.Property(x => x.TimeoutSeconds).HasDefaultValue(60);
            e.Property(x => x.MaxRetries).HasDefaultValue(0);
            e.Property(x => x.DisallowConcurrent).HasDefaultValue(true);
            e.HasIndex(x => x.NextRunAt);
            e.HasIndex(x => x.Enabled);
        });

        modelBuilder.Entity<TaskRun>(e =>
        {
            e.ToTable("TaskRuns");
            e.HasKey(x => x.Id);
            e.Property(x => x.TaskName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Trigger).HasConversion<int>();
            e.Property(x => x.Message).HasMaxLength(2000);
            e.Property(x => x.Attempt).HasDefaultValue(1);
            e.HasIndex(x => x.TaskId);
            e.HasIndex(x => x.StartedAt);
        });
            base.OnModelCreating(modelBuilder);
    }
}
