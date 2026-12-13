using Platform.Apps.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.ModuleRuntime;

namespace Platform.Apps.Application;

/// <summary>查询：当前用户可操作的模块集合（按 manifest 权限点过滤）。</summary>
public sealed record ListOperableAppsQuery(IReadOnlyCollection<string> Permissions, bool IsAdmin)
    : IQuery<IReadOnlyList<OperableAppDto>>;

public sealed class ListOperableAppsHandler(ModuleCatalog catalog)
    : IQueryHandler<ListOperableAppsQuery, IReadOnlyList<OperableAppDto>>
{
    public Task<IReadOnlyList<OperableAppDto>> HandleAsync(ListOperableAppsQuery query, CancellationToken ct = default)
    {
        var granted = new HashSet<string>(query.Permissions, StringComparer.OrdinalIgnoreCase);
        var canSeeAll = query.IsAdmin || granted.Contains("*");

        var apps = catalog.Modules
            .Where(m => m.State == ModuleState.Running)
            .Where(m =>
            {
                var required = m.Manifest.Permissions ?? [];
                return canSeeAll
                       || required.Length == 0
                       || required.Any(p => !string.IsNullOrWhiteSpace(p.Key) && granted.Contains(p.Key));
            })
            .OrderBy(m => m.Manifest.DisplayOrder)
            .ThenBy(m => m.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .Select(m =>
            {
                var menu = m.Manifest.Menu?.FirstOrDefault();
                return new OperableAppDto
                {
                    Id = m.Manifest.Id,
                    Name = string.IsNullOrWhiteSpace(m.Manifest.DisplayName) ? m.Manifest.Id : m.Manifest.DisplayName,
                    Description = m.Manifest.Description ?? "",
                    Icon = string.IsNullOrWhiteSpace(menu?.Icon) ? "appstore" : menu!.Icon,
                    Path = string.IsNullOrWhiteSpace(menu?.Path) ? "#" : menu!.Path,
                    PermissionCount = (m.Manifest.Permissions ?? []).Length
                };
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<OperableAppDto>>(apps);
    }
}
