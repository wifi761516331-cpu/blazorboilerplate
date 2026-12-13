using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Projects.Application;
using Platform.Projects.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Projects.Infrastructure;

/// <summary>
/// 项目模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 projects.db；存储"下载"到本地的 SkillHub 技能快照。
/// </summary>
public sealed class ProjectsDbContext(DbContextOptions<ProjectsDbContext> options, IDispatcher? dispatcher = null,
    IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IProjectsDbContext
{
    public DbSet<SkillItem> Skills => Set<SkillItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SkillItem>(e =>
        {
            e.ToTable("SkillItems");
            e.HasKey(x => x.Id);
            e.Property(x => x.Slug).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
            e.Property(x => x.Name).HasMaxLength(300).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.IconUrl).HasMaxLength(500);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.Publisher).HasMaxLength(200);
        });
            base.OnModelCreating(modelBuilder);
    }
}
