using BlazorBoilerplate.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Platform.Localization.Application;
using Platform.Localization.Domain;

namespace Platform.Localization.Infrastructure;

/// <summary>
/// <see cref="LocalizationDbContext"/> 基础设施扩展方法：
/// 提供启动建库播种与 ChannelBus 模块词典同步/清理（底层操作复用 <see cref="LocalizationDbOperations"/>）。
/// </summary>
public static class LocalizationDbContextExtensions
{
    public static void InvalidateBundleCache() => LocalizationDbOperations.InvalidateBundleCache();

    public static async Task EnsureSeededAsync(
        this LocalizationDbContext db,
        IHostEnvironment hostEnv,
        IConfiguration configuration,
        CancellationToken ct = default)
    {
        if (db.Database.IsRelational())
            await db.Database.EnsureSchemaAsync(ct);

        if (!await db.Languages.AnyAsync(ct))
        {
            var now = DateTime.UtcNow;
            db.Languages.AddRange(
                Language.Create(
                    Language.DefaultSeedCulture,
                    "Chinese (Simplified)",
                    "简体中文",
                    "zh",
                    "CN",
                    rtl: false,
                    isDefault: true,
                    published: true,
                    displayOrder: 1,
                    now: now),
                Language.Create(
                    Language.FallbackCulture,
                    "English (United States)",
                    "English",
                    "en",
                    "US",
                    rtl: false,
                    isDefault: false,
                    published: true,
                    displayOrder: 2,
                    now: now));
            await db.SaveChangesAsync(ct);
        }

        await ((ILocalizationDbContext)db).SyncBuiltInAsync(new BuiltInLocalizationProvider(hostEnv, configuration), ct);
    }

    /// <summary>响应 sf:localization/upsert/{moduleId} 频道消息，同步单个模块的各语言词典（保护人工覆盖词条）。</summary>
    public static async Task<int> SyncModuleResourcesAsync(
        this LocalizationDbContext db,
        string moduleId,
        Dictionary<string, Dictionary<string, string>> bundlesByCulture,
        CancellationToken ct = default)
    {
        if (bundlesByCulture.Count == 0) return 0;

        if (db.Database.IsRelational())
            await db.Database.EnsureSchemaAsync(ct);

        var languages = await db.Languages.AsNoTracking().ToListAsync(ct);
        var langByCulture = languages.ToDictionary(l => l.Culture, StringComparer.OrdinalIgnoreCase);

        var now = DateTime.UtcNow;
        var synced = 0;

        foreach (var (culture, entries) in bundlesByCulture)
        {
            if (entries.Count == 0 || !langByCulture.TryGetValue(culture, out var lang))
                continue;

            var existing = await db.Resources
                .Where(r => r.LanguageId == lang.Id)
                .ToDictionaryAsync(r => r.ResourceName, StringComparer.OrdinalIgnoreCase, ct);

            foreach (var (key, val) in entries)
            {
                if (string.IsNullOrWhiteSpace(key)) continue;
                synced += LocalizationDbOperations.UpsertBuiltInRow(db, existing, lang.Id, moduleId, key.Trim(), val ?? "", now);
            }
        }

        if (synced > 0)
        {
            await db.SaveChangesAsync(ct);
            LocalizationDbOperations.InvalidateBundleCache();
        }
        return synced;
    }

    /// <summary>响应 sf:localization/remove/{moduleId} 频道消息，清理已卸载模块的未人工修改内置词条。</summary>
    public static async Task<int> RemoveModuleResourcesAsync(
        this LocalizationDbContext db,
        string moduleId,
        CancellationToken ct = default)
    {
        if (db.Database.IsRelational())
            await db.Database.EnsureSchemaAsync(ct);

        var mod = moduleId.Trim().ToLower();
        var removed = await db.Resources
            .Where(r => r.ModuleId.ToLower() == mod && r.IsFromModule && !r.IsTouched)
            .ExecuteDeleteAsync(ct);

        if (removed > 0)
            LocalizationDbOperations.InvalidateBundleCache();
        return removed;
    }
}
