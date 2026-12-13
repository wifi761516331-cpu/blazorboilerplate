using Microsoft.EntityFrameworkCore;
using Platform.Articles.Domain;

namespace Platform.Articles.Application;

/// <summary>资讯模块只读/写入契约（Application 层不依赖 Infrastructure）。</summary>
public interface IArticleDbContext
{
    DbSet<TechNewsItem> News { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
