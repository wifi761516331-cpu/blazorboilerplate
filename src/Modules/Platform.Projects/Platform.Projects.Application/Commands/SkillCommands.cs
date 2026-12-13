using Microsoft.EntityFrameworkCore;
using Platform.Projects.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Projects.Application;

/// <summary>命令：把 SkillHub 技能"下载"到模块库——后台拉取 zip 包落盘 + 元数据入库（按 slug+handle 幂等），返回包文件名。</summary>
public sealed record DownloadSkillCommand(string Slug, string? Handle = null) : ICommand<string>;

public sealed class DownloadSkillHandler(ISkillHubClient client, IProjectsDbContext db, SetupService setup)
    : ICommandHandler<DownloadSkillCommand, string>
{
    public async Task<string> HandleAsync(DownloadSkillCommand command, CancellationToken ct = default)
    {
        var slug = (command.Slug ?? "").Trim();
        var handle = (command.Handle ?? "").Trim();
        if (slug.Length == 0)
            throw new DomainRuleException("技能标识不能为空。");

        // slug 在 SkillHub 上不唯一，handle（发布者）用于消歧；无 handle 时按最高分匹配
        var source = (await client.GetTopSkillsAsync(30, ct: ct)).Items
            .FirstOrDefault(x => x.Slug == slug && (handle.Length == 0 || x.Handle == handle))
            ?? throw new DomainRuleException("该技能不在当前 SkillHub 榜单中，无法下载。");

        // 后台拉取 zip 包并写入数据目录（projects/skills/{slug}.zip）
        var bytes = await client.DownloadPackageAsync(slug, source.Handle, ct)
            ?? throw new DomainRuleException("技能包下载失败，请稍后重试。");
        var directory = Path.Combine(setup.DataDirectory, "projects", "skills");
        Directory.CreateDirectory(directory);
        var fileName = $"{slug}.zip";
        await File.WriteAllBytesAsync(Path.Combine(directory, fileName), bytes, ct);

        var existing = await db.Skills.FirstOrDefaultAsync(s => s.Slug == slug, ct);
        if (existing is not null)
        {
            // 幂等：已存在则刷新统计快照并更新包路径（保持 EF 跟踪实体，直接改字段）
            existing.RefreshSnapshot(source.Name, source.Description, source.Url, source.IconUrl,
                source.Category, source.Publisher, source.Score, source.Downloads,
                source.Installs, source.Stars, source.UpdatedAtUtc);
            existing.MarkPackageSaved($"projects/skills/{fileName}");
            await db.SaveChangesAsync(ct);
            return fileName;
        }

        var item = SkillItem.Create(slug, source.Name, source.Description, source.Url,
            source.IconUrl, source.Category, source.Publisher, source.Score, source.Downloads,
            source.Installs, source.Stars, source.UpdatedAtUtc);
        item.MarkPackageSaved($"projects/skills/{fileName}");
        db.Skills.Add(item);
        await db.SaveChangesAsync(ct);
        return fileName;
    }
}

/// <summary>查询：已下载技能的 slug 清单（前端标记"已下载"）。</summary>
public sealed record ListDownloadedSlugsQuery : IQuery<IReadOnlyList<string>>;

public sealed class ListDownloadedSlugsHandler(IProjectsDbContext db)
    : IQueryHandler<ListDownloadedSlugsQuery, IReadOnlyList<string>>
{
    public async Task<IReadOnlyList<string>> HandleAsync(ListDownloadedSlugsQuery query, CancellationToken ct = default) =>
        await db.Skills.Select(s => s.Slug).ToListAsync(ct);
}

/// <summary>查询：已下载技能完整列表。</summary>
public sealed record ListDownloadedSkillsQuery(int Take = 50) : IQuery<IReadOnlyList<SkillItemDto>>;

public sealed class ListDownloadedSkillsHandler(IProjectsDbContext db)
    : IQueryHandler<ListDownloadedSkillsQuery, IReadOnlyList<SkillItemDto>>
{
    public async Task<IReadOnlyList<SkillItemDto>> HandleAsync(ListDownloadedSkillsQuery query, CancellationToken ct = default) =>
        await db.Skills
            .OrderByDescending(s => s.UpdatedAtUtc)
            .Take(Math.Clamp(query.Take, 1, 200))
            .Select(s => new SkillItemDto
            {
                Slug = s.Slug,
                Name = s.Name,
                Description = s.Description,
                Url = s.Url,
                IconUrl = s.IconUrl,
                Category = s.Category,
                Publisher = s.Publisher,
                Score = s.Score,
                Downloads = s.Downloads,
                Installs = s.Installs,
                Stars = s.Stars,
                UpdatedAtUtc = s.UpdatedAtUtc
            })
            .ToListAsync(ct);
}
