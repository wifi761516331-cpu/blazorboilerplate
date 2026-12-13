using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Platform.Localization.Domain;
using BlazorBoilerplate.Core;

namespace Platform.Localization.Application;

/// <summary>
/// 基于 <see cref="ILocalizationDbContext"/> 的应用层查询、同步、导入导出与运行时词典缓存操作。
/// </summary>
public static class LocalizationDbOperations
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> BundleCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static void InvalidateBundleCache() => BundleCache.Clear();

    public static async Task<int> SyncBuiltInAsync(
        this ILocalizationDbContext db,
        IBuiltInLocalizationProvider builtIn,
        CancellationToken ct = default)
    {
        var languages = await db.Languages.AsNoTracking().ToListAsync(ct);
        var synced = 0;
        var now = DateTime.UtcNow;

        // 1. 同步宿主核心（core）内置词条
        foreach (var lang in languages)
        {
            if (!lang.Culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
                !lang.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                continue;

            var existing = await db.Resources
                .Where(r => r.LanguageId == lang.Id)
                .ToDictionaryAsync(r => r.ResourceName, StringComparer.OrdinalIgnoreCase, ct);

            foreach (var seed in builtIn.CoreEntries)
            {
                var val = builtIn.GetValueForSeed(seed, lang.Culture);
                synced += UpsertBuiltInRow(db, existing, lang.Id, seed.ModuleId, seed.Key, val, now);
            }
        }

        // 2. 扫描每个已安装模块自治维护的 localization/{culture}.json（支持任意语言与任意模块）
        var moduleBundles = await builtIn.ReadModuleBundlesAsync(ct);
        if (moduleBundles.Count > 0)
        {
            var langByCulture = languages.ToDictionary(l => l.Culture, StringComparer.OrdinalIgnoreCase);
            var existingByLang = new Dictionary<Guid, Dictionary<string, LocaleStringResource>>();

            foreach (var (moduleId, culture, entries) in moduleBundles)
            {
                if (!langByCulture.TryGetValue(culture, out var lang) || entries.Count == 0)
                    continue;

                if (!existingByLang.TryGetValue(lang.Id, out var existing))
                {
                    existing = await db.Resources
                        .Where(r => r.LanguageId == lang.Id)
                        .ToDictionaryAsync(r => r.ResourceName, StringComparer.OrdinalIgnoreCase, ct);
                    existingByLang[lang.Id] = existing;
                }

                foreach (var (key, val) in entries)
                {
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    synced += UpsertBuiltInRow(db, existing, lang.Id, moduleId, key.Trim(), val ?? "", now);
                }
            }
        }

        if (synced > 0)
            await db.SaveChangesAsync(ct);

        InvalidateBundleCache();
        return synced;
    }

    public static async Task<LanguageSummaryDto[]> GetLanguagesAsync(
        this ILocalizationDbContext db,
        IBuiltInLocalizationProvider builtIn,
        bool onlyPublished = false,
        CancellationToken ct = default)
    {
        var query = db.Languages.AsNoTracking();
        if (onlyPublished)
            query = query.Where(l => l.Published);

        var languages = await query
            .OrderBy(l => l.DisplayOrder)
            .ThenBy(l => l.Culture)
            .ToListAsync(ct);

        var stats = await db.Resources.AsNoTracking()
            .GroupBy(r => r.LanguageId)
            .Select(g => new
            {
                LanguageId = g.Key,
                Count = g.Count(),
                Touched = g.Count(x => x.IsTouched)
            })
            .ToDictionaryAsync(x => x.LanguageId, ct);

        var baselineCount = await db.Resources.AsNoTracking()
            .Select(r => r.ResourceName)
            .Distinct()
            .CountAsync(ct);
        if (baselineCount == 0)
            baselineCount = builtIn.CoreEntries.Count;

        return languages.Select(l =>
        {
            stats.TryGetValue(l.Id, out var st);
            return new LanguageSummaryDto(
                l.Id, l.Culture, l.Name, l.DisplayName, l.UniqueSeoCode, l.FlagCode,
                l.Rtl, l.IsDefault, l.Published, l.DisplayOrder,
                st?.Count ?? 0, st?.Touched ?? 0, baselineCount, l.ModifiedAtUtc);
        }).ToArray();
    }

    public static async Task<Dictionary<string, string>> ExportDictionaryAsync(
        this ILocalizationDbContext db,
        string culture,
        string? moduleId,
        CancellationToken ct = default)
    {
        var lang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Culture.ToLower() == culture.Trim().ToLower(), ct)
            ?? throw new DomainRuleException($"未找到语言 {culture}。");

        var query = db.Resources.AsNoTracking().Where(r => r.LanguageId == lang.Id);
        if (!string.IsNullOrWhiteSpace(moduleId))
        {
            var m = moduleId.Trim().ToLower();
            query = query.Where(r => r.ModuleId.ToLower() == m);
        }

        var list = await query.OrderBy(r => r.ResourceName).ToListAsync(ct);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list)
            result[item.ResourceName] = item.ResourceValue;
        return result;
    }

    public static async Task<int> ImportDictionaryAsync(
        this ILocalizationDbContext db,
        string culture,
        string? moduleId,
        IDictionary<string, string> entries,
        bool overwriteTouched,
        string actor,
        CancellationToken ct = default)
    {
        if (entries.Count == 0) return 0;

        var lang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Culture.ToLower() == culture.Trim().ToLower(), ct)
            ?? throw new DomainRuleException($"未找到语言 {culture}。");

        var existing = await db.Resources
            .Where(r => r.LanguageId == lang.Id)
            .ToDictionaryAsync(r => r.ResourceName, StringComparer.OrdinalIgnoreCase, ct);

        var defaultMod = string.IsNullOrWhiteSpace(moduleId) ? "core" : moduleId.Trim();
        var now = DateTime.UtcNow;
        var count = 0;

        foreach (var (rawKey, rawVal) in entries)
        {
            var key = (rawKey ?? "").Trim();
            if (string.IsNullOrWhiteSpace(key)) continue;

            if (existing.TryGetValue(key, out var rec))
            {
                if (rec.IsTouched && !overwriteTouched)
                    continue;
                rec.UpdateValue(rawVal ?? "", actor, now: now);
                count++;
            }
            else
            {
                var inferredMod = InferModuleId(key, defaultMod);
                var created = LocaleStringResource.Create(
                    lang.Id, inferredMod, key, rawVal ?? "",
                    isFromModule: false, isTouched: true, updatedBy: actor, now: now);
                db.Resources.Add(created);
                existing[key] = created;
                count++;
            }
        }

        if (count > 0)
        {
            await db.SaveChangesAsync(ct);
            InvalidateBundleCache();
        }
        return count;
    }

    /// <summary>
    /// 运行时合并词典（blazorboilerplate 回退链）：
    /// 基准语言 (en-US) → 父文化 (如 zh) → 目标文化 (如 zh-CN)，结果按文化缓存。
    /// </summary>
    public static async Task<Dictionary<string, string>> GetMergedBundleAsync(
        this ILocalizationDbContext db,
        IBuiltInLocalizationProvider builtIn,
        string? culture,
        CancellationToken ct = default)
    {
        var targetCulture = string.IsNullOrWhiteSpace(culture)
            ? (await db.Languages.AsNoTracking().Where(l => l.IsDefault).Select(l => l.Culture).FirstOrDefaultAsync(ct)
                ?? Language.DefaultSeedCulture)
            : culture.Trim();

        if (BundleCache.TryGetValue(targetCulture, out var cached))
            return cached;

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. 兜底内置英文词典
        foreach (var seed in builtIn.CoreEntries)
            merged[seed.Key] = seed.EnUs;

        var languages = await db.Languages.AsNoTracking().ToListAsync(ct);
        var fallbackLang = languages.FirstOrDefault(l =>
            string.Equals(l.Culture, Language.FallbackCulture, StringComparison.OrdinalIgnoreCase));
        var targetLang = languages.FirstOrDefault(l =>
            string.Equals(l.Culture, targetCulture, StringComparison.OrdinalIgnoreCase));

        // 父文化匹配（如 zh-TW → zh-* 中排序靠前的一条）
        var dash = targetCulture.IndexOf('-');
        var parentPrefix = dash > 0 ? targetCulture[..dash] : targetCulture;
        var parentLang = targetLang is null
            ? languages.OrderBy(l => l.DisplayOrder)
                .FirstOrDefault(l => l.Culture.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
            : null;

        var chain = new List<Guid>();
        if (fallbackLang is not null) chain.Add(fallbackLang.Id);
        if (parentLang is not null && !chain.Contains(parentLang.Id)) chain.Add(parentLang.Id);
        if (targetLang is not null && !chain.Contains(targetLang.Id)) chain.Add(targetLang.Id);

        if (chain.Count > 0)
        {
            var rows = await db.Resources.AsNoTracking()
                .Where(r => chain.Contains(r.LanguageId))
                .ToListAsync(ct);

            foreach (var langId in chain)
            {
                foreach (var r in rows.Where(x => x.LanguageId == langId))
                {
                    if (!string.IsNullOrWhiteSpace(r.ResourceValue))
                        merged[r.ResourceName] = r.ResourceValue;
                }
            }
        }

        BundleCache[targetCulture] = merged;
        return merged;
    }

    public static int UpsertBuiltInRow(
        ILocalizationDbContext db,
        Dictionary<string, LocaleStringResource> existing,
        Guid languageId,
        string moduleId,
        string key,
        string val,
        DateTime now)
    {
        if (existing.TryGetValue(key, out var rec))
            return rec.SyncFromModule(moduleId, val, now) ? 1 : 0;

        var created = LocaleStringResource.Create(
            languageId, moduleId, key, val,
            isFromModule: true, isTouched: false, updatedBy: "system", now: now);
        db.Resources.Add(created);
        existing[key] = created;
        return 1;
    }

    private static string InferModuleId(string key, string fallback)
    {
        var dot = key.IndexOf('.');
        if (dot <= 0) return fallback;
        var prefix = key[..dot].ToLowerInvariant();
        return prefix is "identity" or "menus" or "settings" or "auditing" or "files" or "notifications" or "tasks" or "localization"
            ? prefix
            : fallback;
    }
}
