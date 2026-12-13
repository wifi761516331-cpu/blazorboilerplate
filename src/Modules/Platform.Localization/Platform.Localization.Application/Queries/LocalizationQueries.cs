using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Platform.Localization.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Localization.Application;

// ---------- 语言与词典查询 CQRS ----------

public sealed record GetLanguagesQuery(bool OnlyPublished) : IQuery<LanguageSummaryDto[]>;

public sealed record GetLocalizationBundleQuery(string? Culture) : IQuery<Dictionary<string, string>>;

public sealed record GetAvailableCulturesQuery() : IQuery<CultureOptionDto[]>;

public sealed record GetLocalizationModulesQuery() : IQuery<string[]>;

public sealed record QueryLocalizationResourcesQuery(
    string Culture = "zh-CN",
    string? ModuleId = null,
    string? Keyword = null,
    bool OnlyMissing = false,
    int PageIndex = 1,
    int PageSize = 10) : IQuery<PagedResult<ResourceItemDto>>;

public sealed record ExportLocalizationResourcesQuery(
    string Culture = "zh-CN",
    string? ModuleId = null,
    string Format = "json") : IQuery<ExportedLocalizationFileDto>;

public sealed class GetLanguagesHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : IQueryHandler<GetLanguagesQuery, LanguageSummaryDto[]>
{
    public Task<LanguageSummaryDto[]> HandleAsync(GetLanguagesQuery query, CancellationToken ct = default) =>
        db.GetLanguagesAsync(builtIn, onlyPublished: query.OnlyPublished, ct);
}

public sealed class GetLocalizationBundleHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn,
    ISettingsService settings) : IQueryHandler<GetLocalizationBundleQuery, Dictionary<string, string>>
{
    public async Task<Dictionary<string, string>> HandleAsync(GetLocalizationBundleQuery query, CancellationToken ct = default)
    {
        var bundle = await db.GetMergedBundleAsync(builtIn, query.Culture, ct);
        if (settings.GetBool("localization.fallbackToKey", false))
        {
            foreach (var entry in builtIn.CoreEntries)
            {
                if (!bundle.TryGetValue(entry.Key, out var val) || string.IsNullOrWhiteSpace(val))
                    bundle[entry.Key] = entry.Key;
            }
        }
        return bundle;
    }
}

public sealed class GetAvailableCulturesHandler : IQueryHandler<GetAvailableCulturesQuery, CultureOptionDto[]>
{
    private static readonly Lazy<CultureOptionDto[]> AllCultures = new(BuildCultureOptions);

    public Task<CultureOptionDto[]> HandleAsync(GetAvailableCulturesQuery query, CancellationToken ct = default) =>
        Task.FromResult(AllCultures.Value);

    private static CultureOptionDto[] BuildCultureOptions()
    {
        var list = new List<CultureOptionDto>();
        foreach (var c in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            if (string.IsNullOrEmpty(c.Name) || !c.Name.Contains('-')) continue;
            try
            {
                var region = new RegionInfo(c.Name);
                var iso2 = region.TwoLetterISORegionName;
                if (iso2.Length != 2 || !iso2.All(char.IsLetter)) continue; // 跳过 en-001 等数字区域
                list.Add(new CultureOptionDto(
                    c.Name, c.EnglishName, c.NativeName,
                    c.TwoLetterISOLanguageName, iso2.ToUpperInvariant(), c.TextInfo.IsRightToLeft));
            }
            catch (ArgumentException) { }
        }
        return [.. list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)];
    }
}

public sealed class GetLocalizationModulesHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : IQueryHandler<GetLocalizationModulesQuery, string[]>
{
    public async Task<string[]> HandleAsync(GetLocalizationModulesQuery query, CancellationToken ct = default)
    {
        var dbModules = await db.Resources.AsNoTracking()
            .Select(r => r.ModuleId)
            .Distinct()
            .ToListAsync(ct);

        var builtInModules = builtIn.CoreEntries.Select(e => e.ModuleId);
        return dbModules.Concat(builtInModules)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

public sealed class QueryLocalizationResourcesHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : IQueryHandler<QueryLocalizationResourcesQuery, PagedResult<ResourceItemDto>>
{
    public async Task<PagedResult<ResourceItemDto>> HandleAsync(QueryLocalizationResourcesQuery query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.PageIndex);
        var pageSize = Math.Clamp(query.PageSize, 10, 200);

        var targetLang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Culture.ToLower() == query.Culture.Trim().ToLower(), ct)
            ?? throw new DomainRuleException($"未找到语言 {query.Culture}。");

        var refLang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.IsDefault, ct)
            ?? await db.Languages.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Culture == Language.FallbackCulture, ct);

        var allResources = await db.Resources.AsNoTracking().ToListAsync(ct);
        var targetMap = allResources
            .Where(r => r.LanguageId == targetLang.Id)
            .ToDictionary(r => r.ResourceName, StringComparer.OrdinalIgnoreCase);

        var refMap = refLang is null
            ? new Dictionary<string, LocaleStringResource>(StringComparer.OrdinalIgnoreCase)
            : allResources
                .Where(r => r.LanguageId == refLang.Id)
                .ToDictionary(r => r.ResourceName, StringComparer.OrdinalIgnoreCase);

        // 汇总全局键集合（所有语言已有的 + 内置词典键）
        var keyMeta = new Dictionary<string, (string ModuleId, string? RefVal, bool IsBuiltIn)>(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in builtIn.CoreEntries)
        {
            var refVal = refLang is not null && refMap.TryGetValue(seed.Key, out var r)
                ? r.ResourceValue
                : seed.ZhCn;
            keyMeta[seed.Key] = (seed.ModuleId, refVal, true);
        }
        foreach (var r in allResources)
        {
            if (!keyMeta.ContainsKey(r.ResourceName))
            {
                refMap.TryGetValue(r.ResourceName, out var refRec);
                keyMeta[r.ResourceName] = (r.ModuleId, refRec?.ResourceValue ?? r.ResourceValue, r.IsFromModule);
            }
        }

        var rows = new List<ResourceItemDto>(keyMeta.Count);
        foreach (var (key, meta) in keyMeta)
        {
            var hasTarget = targetMap.TryGetValue(key, out var rec);
            var mod = hasTarget ? rec!.ModuleId : meta.ModuleId;
            var missing = !hasTarget || string.IsNullOrWhiteSpace(rec!.ResourceValue);

            if (!string.IsNullOrWhiteSpace(query.ModuleId) &&
                !string.Equals(mod, query.ModuleId.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrWhiteSpace(query.Keyword))
            {
                var q = query.Keyword.Trim();
                var hit = key.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (hasTarget && rec!.ResourceValue.Contains(q, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(meta.RefVal) && meta.RefVal.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (!hit) continue;
            }

            rows.Add(new ResourceItemDto(
                hasTarget ? rec!.Id : null,
                targetLang.Culture,
                mod,
                key,
                hasTarget ? rec!.ResourceValue : "",
                meta.RefVal,
                hasTarget ? rec!.IsFromModule : meta.IsBuiltIn,
                hasTarget && rec!.IsTouched,
                missing,
                hasTarget ? rec!.UpdatedBy : "-",
                hasTarget ? rec!.ModifiedAtUtc : null));
        }

        IEnumerable<ResourceItemDto> filtered = query.OnlyMissing ? rows.Where(r => r.IsMissing) : rows;
        var ordered = filtered
            .OrderByDescending(r => r.IsMissing)
            .ThenBy(r => r.ModuleId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ResourceName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var paged = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new PagedResult<ResourceItemDto>
        {
            Items = paged,
            TotalCount = ordered.Count,
            PageIndex = page,
            PageSize = pageSize
        };
    }
}

public sealed class ExportLocalizationResourcesHandler(ILocalizationDbContext db)
    : IQueryHandler<ExportLocalizationResourcesQuery, ExportedLocalizationFileDto>
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public async Task<ExportedLocalizationFileDto> HandleAsync(ExportLocalizationResourcesQuery query, CancellationToken ct = default)
    {
        if (string.Equals(query.Format, "xml", StringComparison.OrdinalIgnoreCase))
        {
            var lang = await db.Languages.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Culture.ToLower() == query.Culture.Trim().ToLower(), ct)
                ?? throw new DomainRuleException($"未找到语言 {query.Culture}。");
            var xmlDict = await db.ExportDictionaryAsync(query.Culture, query.ModuleId, ct);
            var root = new XElement("Language",
                new XAttribute("Name", lang.Name),
                new XAttribute("Culture", lang.Culture),
                xmlDict.Select(kv => new XElement("LocaleResource",
                    new XAttribute("Name", kv.Key),
                    new XElement("Value", kv.Value))));
            var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
            using var sw = new StringWriter(new StringBuilder());
            doc.Save(sw);
            return new ExportedLocalizationFileDto(
                Encoding.UTF8.GetBytes(sw.ToString()),
                "application/xml; charset=utf-8",
                $"localization-{query.Culture}.xml");
        }

        var dict = await db.ExportDictionaryAsync(query.Culture, query.ModuleId, ct);
        var json = JsonSerializer.Serialize(dict, IndentedJson);
        return new ExportedLocalizationFileDto(
            Encoding.UTF8.GetBytes(json),
            "application/json; charset=utf-8",
            $"localization-{query.Culture}.json");
    }
}
