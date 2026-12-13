using BlazorBoilerplate.Cqrs;

namespace Platform.Projects.Application;

/// <summary>分页结果 DTO：SkillHub 榜单条目 + 总数（供前端分页器使用）。</summary>
public sealed record PagedSkillListDto(
    IReadOnlyList<SkillItemDto> Items,
    long Total,
    int Page,
    int PageSize);

/// <summary>SkillHub 客户端契约（Infrastructure 实现）。</summary>
public interface ISkillHubClient
{
    /// <summary>按 score 排序的热门技能分页（page 从 1 起；refresh=true 跳过缓存强制拉取）。</summary>
    Task<PagedSkillListDto> GetTopSkillsAsync(int take, int page = 1, bool refresh = false, CancellationToken ct = default);

    /// <summary>从 SkillHub 官方下载接口拉取技能 zip 包（api/v1/download?slug=…&namespace=发布者）；失败返回 null。</summary>
    Task<byte[]?> DownloadPackageAsync(string slug, string? handle = null, CancellationToken ct = default);
}

/// <summary>查询：按 score 排序的热门技能分页（refresh 强制绕过缓存）。</summary>
public sealed record ListTopSkillsQuery(int Take = 30, int Page = 1, bool Refresh = false) : IQuery<PagedSkillListDto>;

public sealed class ListTopSkillsHandler(ISkillHubClient client)
    : IQueryHandler<ListTopSkillsQuery, PagedSkillListDto>
{
    public Task<PagedSkillListDto> HandleAsync(ListTopSkillsQuery query, CancellationToken ct = default) =>
        client.GetTopSkillsAsync(Math.Clamp(query.Take, 1, 30), Math.Clamp(query.Page, 1, 100),
            query.Refresh, ct);
}
