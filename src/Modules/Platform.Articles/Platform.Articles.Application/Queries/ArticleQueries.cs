using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Core;

namespace Platform.Articles.Application;

/// <summary>查询：最近 N 条科技资讯。</summary>
public sealed record ListTechNewsQuery(int Take = 20) : IQuery<IReadOnlyList<TechNewsDto>>;

public sealed class ListTechNewsHandler(IArticleDbContext db)
    : IQueryHandler<ListTechNewsQuery, IReadOnlyList<TechNewsDto>>
{
    public async Task<IReadOnlyList<TechNewsDto>> HandleAsync(ListTechNewsQuery query, CancellationToken ct = default) =>
        await db.News.AsNoTracking()
            .OrderByDescending(x => x.PublishedAtUtc)
            .Take(Math.Clamp(query.Take, 1, 50))
            .ProjectToType<TechNewsDto>()
            .ToListAsync(ct);
}

/// <summary>资讯抓取器契约（Infrastructure 实现，Application 只依赖抽象）。</summary>
public interface ITechNewsFetcher
{
    Task<int> RefreshAsync(CancellationToken ct = default);
}

/// <summary>命令：立即重新抓取国内外科技新闻。</summary>
public sealed record RefreshTechNewsCommand : ICommand<int>;

public sealed class RefreshTechNewsHandler(ITechNewsFetcher fetcher)
    : ICommandHandler<RefreshTechNewsCommand, int>
{
    public Task<int> HandleAsync(RefreshTechNewsCommand command, CancellationToken ct = default) =>
        fetcher.RefreshAsync(ct);
}
