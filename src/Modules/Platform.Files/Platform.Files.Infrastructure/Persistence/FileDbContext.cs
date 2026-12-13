using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Files.Application;
using Platform.Files.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Files.Infrastructure;

/// <summary>
/// 文件模块独立 DbContext（各业务模块独立建库，ADR-0003）。
/// SQLite 独立文件 files.db；文件按上传时间、名称建索引。
/// </summary>
public sealed class FileDbContext(DbContextOptions<FileDbContext> options, IDispatcher? dispatcher = null, IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IFileDbContext
{
    public DbSet<StoredFile> Files => Set<StoredFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoredFile>(e =>
        {
            e.ToTable("Files");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(260).IsRequired();
            e.Property(x => x.StorageKey).HasMaxLength(120).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(150);
            e.Property(x => x.StorageProvider).HasMaxLength(30);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.Name);
        });
            base.OnModelCreating(modelBuilder);
    }
}
