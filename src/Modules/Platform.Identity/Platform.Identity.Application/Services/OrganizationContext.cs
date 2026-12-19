using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Caching;
using BlazorBoilerplate.Abstractions.Organization;

namespace Platform.Identity.Application.Services;

/// <summary>
/// 组织数据权限上下文（身份模块实现，框架层只依赖 IOrganizationContext 契约）。
/// <para>解析当前用户主组织，沿 ParentId 向下 BFS 收集"自己 + 所有后代"作为可见范围（上级看下级）；
/// 结果按当前用户 Id 缓存在 IPerRequestCache（请求级，组织变更天然不陈旧）。</para>
/// <para>管理员（* 权限 / Administrators 角色）bypass 看全量；无组织用户返回空集合，
/// 由消费方按"只看自己创建的"语义降级。</para>
/// <para>注册为单例（与 ICurrentUser / IPerRequestCache 同为"单例外壳 + 请求感知"）：
/// 依赖 IServiceScopeFactory 按需开 scope 查库，不持有 Scoped DbContext，因此可安全桥接给运行期动态加载的模块。</para>
/// </summary>
public sealed class OrganizationContext(
    IServiceScopeFactory scopeFactory,
    ICurrentUser currentUser,
    IPerRequestCache cache) : IOrganizationContext
{
    private const string CacheKeyPrefix = "sf:org:visible:";

    public bool IsBypassed =>
        currentUser.HasPermission("*") ||
        currentUser.Roles.Any(r => string.Equals(r, "Administrators", StringComparison.OrdinalIgnoreCase));

    public Guid? CurrentOrganizationId => ResolveMembership().CurrentOrganizationId;

    public IReadOnlyCollection<Guid> VisibleOrganizationIds =>
        IsBypassed ? Array.Empty<Guid>() : ResolveMembership().VisibleIds;

    private (Guid? CurrentOrganizationId, IReadOnlyCollection<Guid> VisibleIds) ResolveMembership()
    {
        if (!currentUser.IsAuthenticated || !Guid.TryParse(currentUser.UserId, out var userId))
            return (null, Array.Empty<Guid>());

        var cacheKey = CacheKeyPrefix + userId.ToString("N");
        return cache.GetOrAdd(cacheKey, () => LoadMembership(userId));
    }

    private (Guid? CurrentOrganizationId, IReadOnlyCollection<Guid> VisibleIds) LoadMembership(Guid userId)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IIdentityDbContext>();

        // 主组织优先，无主组织取加入时间最早的一个（稳定降级，避免多组织时随机）。
        var membership = db.UserOrganizations.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.JoinedAtUtc)
            .FirstOrDefault();

        if (membership is null)
            return (null, Array.Empty<Guid>());

        var rootId = membership.OrganizationId;

        // 一次性载入全表 (Id, ParentId) 在内存里做向下 BFS：组织规模通常很小，
        // 比逐层 SQL 往返更省；HashSet.Add 的返回值天然防环，与 UpdateOrganization 的防环检测呼应。
        var all = db.OrganizationUnits.AsNoTracking()
            .Select(o => new { o.Id, o.ParentId })
            .ToList();

        var children = all
            .Where(o => o.ParentId.HasValue)
            .GroupBy(o => o.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(o => o.Id).ToArray());

        var visible = new HashSet<Guid>();
        var queue = new Queue<Guid>();
        queue.Enqueue(rootId);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!visible.Add(id))
                continue;
            if (children.TryGetValue(id, out var kids))
                foreach (var kid in kids)
                    queue.Enqueue(kid);
        }

        return (rootId, visible);
    }
}
