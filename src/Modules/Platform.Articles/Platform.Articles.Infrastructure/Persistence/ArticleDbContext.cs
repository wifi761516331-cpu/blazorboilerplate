using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Articles.Application;
using Platform.Articles.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Articles.Infrastructure;

/// <summary>资讯模块独立 DbContext（articles.db）。</summary>
public sealed class ArticleDbContext(DbContextOptions<ArticleDbContext> options, IDispatcher? dispatcher = null, IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IArticleDbContext
{
    public DbSet<TechNewsItem> News => Set<TechNewsItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TechNewsItem>(e =>
        {
            e.ToTable("TechNews");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Url).HasMaxLength(1000).IsRequired();
            e.Property(x => x.Source).HasMaxLength(100);
            e.Property(x => x.Region).HasMaxLength(20);
            e.Property(x => x.Category).HasMaxLength(100);
            e.HasIndex(x => x.PublishedAtUtc);
        });
            base.OnModelCreating(modelBuilder);
    }
}
