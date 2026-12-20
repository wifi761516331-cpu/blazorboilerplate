using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 按当前数据库 Provider 过滤同程序集内的多套迁移目录：
/// <list type="bullet">
///   <item>PostgreSQL（Npgsql）→ 仅加载命名空间含 <c>.Migrations.PostgreSql</c> 的迁移与快照</item>
///   <item>MySQL（MySql.EntityFrameworkCore）→ 仅加载命名空间含 <c>.Migrations.MySql</c> 的迁移与快照</item>
///   <item>SQLite（默认）→ 仅加载非 PostgreSql / MySql 目录的迁移与快照（兼容现有 <c>Migrations/</c>）</item>
/// </list>
/// </summary>
#pragma warning disable EF1001 // 继承内部 MigrationsAssembly 以实现标准 Provider 过滤
public sealed class ProviderFilteredMigrationsAssembly(
    ICurrentDbContext currentContext,
    IDbContextOptions options,
    IMigrationsIdGenerator idGenerator,
    IDiagnosticsLogger<DbLoggerCategory.Migrations> logger)
    : MigrationsAssembly(currentContext, options, idGenerator, logger)
{
    private readonly string _activeProvider = currentContext.Context.Database.ProviderName ?? "";
    private readonly Type _contextType = currentContext.Context.GetType();
    private IReadOnlyDictionary<string, TypeInfo>? _filteredMigrations;
    private ModelSnapshot? _filteredSnapshot;
    private bool _snapshotResolved;

    public override IReadOnlyDictionary<string, TypeInfo> Migrations
    {
        get
        {
            if (_filteredMigrations is not null)
                return _filteredMigrations;

            var dict = new SortedDictionary<string, TypeInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in base.Migrations)
            {
                if (MatchesProvider(kv.Value.Namespace))
                    dict[kv.Key] = kv.Value;
            }
            _filteredMigrations = dict;
            return _filteredMigrations;
        }
    }

    public override ModelSnapshot? ModelSnapshot
    {
        get
        {
            if (_snapshotResolved)
                return _filteredSnapshot;

            _snapshotResolved = true;
            var match = Assembly.DefinedTypes
                .Where(t => !t.IsAbstract
                            && !t.IsGenericTypeDefinition
                            && t.IsSubclassOf(typeof(ModelSnapshot))
                            && t.GetCustomAttribute<DbContextAttribute>()?.ContextType == _contextType
                            && MatchesProvider(t.Namespace))
                .FirstOrDefault();

            _filteredSnapshot = match is not null
                ? (ModelSnapshot?)Activator.CreateInstance(match.AsType())
                : null;
            return _filteredSnapshot;
        }
    }

    private bool MatchesProvider(string? ns)
    {
        var text = ns ?? "";
        if (_activeProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
            return text.Contains(".Migrations.PostgreSql", StringComparison.OrdinalIgnoreCase);

        if (_activeProvider.Contains("MySql", StringComparison.OrdinalIgnoreCase))
            return text.Contains(".Migrations.MySql", StringComparison.OrdinalIgnoreCase);

        // SQLite / 其他：排除 PostgreSql 与 MySql 目录
        return !text.Contains(".Migrations.PostgreSql", StringComparison.OrdinalIgnoreCase)
            && !text.Contains(".Migrations.MySql", StringComparison.OrdinalIgnoreCase);
    }
}
#pragma warning restore EF1001
