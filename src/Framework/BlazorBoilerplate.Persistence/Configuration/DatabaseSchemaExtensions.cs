using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BlazorBoilerplate.Persistence;

/// <summary>多数据库迁移统一入口：所有 DbContext 按当前 Provider 过滤并执行标准 EF Core Migrations。</summary>
public static class DatabaseSchemaExtensions
{
    /// <summary>
    /// 执行当前 DbContext 对应数据库 Provider 的标准 EF Core Migrations
    ///（由 <see cref="ProviderFilteredMigrationsAssembly"/> 自动选择 SQLite / PostgreSQL / MySQL 迁移目录）。
    /// </summary>
    public static Task EnsureSchemaAsync(this DatabaseFacade database, CancellationToken ct = default)
        => database.MigrateAsync(ct);
}
