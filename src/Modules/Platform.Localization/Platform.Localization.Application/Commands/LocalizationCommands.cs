using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Platform.Localization.Domain;
using BlazorBoilerplate.Core;

namespace Platform.Localization.Application;

// ---------- 语言管理 CQRS ----------

public sealed record CreateLanguageCommand(
    string Culture,
    string Name,
    string DisplayName,
    string? UniqueSeoCode,
    string? FlagCode,
    bool Rtl,
    bool IsDefault,
    bool Published,
    int DisplayOrder) : ICommand<LanguageSummaryDto>;

public sealed record UpdateLanguageCommand(
    Guid Id,
    string Name,
    string DisplayName,
    string? UniqueSeoCode,
    string? FlagCode,
    bool Rtl,
    bool IsDefault,
    bool Published,
    int DisplayOrder) : ICommand<LanguageSummaryDto>;

public sealed record DeleteLanguageCommand(Guid Id) : ICommand<bool>;

public sealed class CreateLanguageHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : ICommandHandler<CreateLanguageCommand, LanguageSummaryDto>
{
    public async Task<LanguageSummaryDto> HandleAsync(CreateLanguageCommand cmd, CancellationToken ct)
    {
        var normalizedCulture = (cmd.Culture ?? "").Trim();
        if (string.IsNullOrWhiteSpace(normalizedCulture))
            throw new DomainRuleException("区域文化代码（如 zh-CN / ja-JP）不能为空。");

        if (await db.Languages.AnyAsync(l => l.Culture.ToLower() == normalizedCulture.ToLower(), ct))
            throw new DomainRuleException($"语言 {normalizedCulture} 已存在。");

        if (cmd.IsDefault)
        {
            await db.Languages.Where(l => l.IsDefault)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
        }

        var entity = Language.Create(
            normalizedCulture,
            cmd.Name,
            cmd.DisplayName,
            cmd.UniqueSeoCode,
            cmd.FlagCode,
            cmd.Rtl,
            cmd.IsDefault,
            cmd.Published,
            cmd.DisplayOrder);
        db.Languages.Add(entity);
        await db.SaveChangesAsync(ct);

        LocalizationDbOperations.InvalidateBundleCache();
        var list = await db.GetLanguagesAsync(builtIn, false, ct);
        return list.First(l => l.Id == entity.Id);
    }
}

public sealed class UpdateLanguageHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : ICommandHandler<UpdateLanguageCommand, LanguageSummaryDto>
{
    public async Task<LanguageSummaryDto> HandleAsync(UpdateLanguageCommand cmd, CancellationToken ct)
    {
        var entity = await db.Languages.FirstOrDefaultAsync(l => l.Id == cmd.Id, ct)
            ?? throw new KeyNotFoundException("指定的语言不存在。");

        var becomingDefault = cmd.IsDefault && !entity.IsDefault;
        entity.Update(
            cmd.Name,
            cmd.DisplayName,
            cmd.UniqueSeoCode,
            cmd.FlagCode,
            cmd.Rtl,
            cmd.IsDefault,
            cmd.Published,
            cmd.DisplayOrder);

        if (becomingDefault)
        {
            await db.Languages.Where(l => l.Id != cmd.Id && l.IsDefault)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
        }

        await db.SaveChangesAsync(ct);
        LocalizationDbOperations.InvalidateBundleCache();

        var list = await db.GetLanguagesAsync(builtIn, false, ct);
        return list.First(l => l.Id == entity.Id);
    }
}

public sealed class DeleteLanguageHandler(ILocalizationDbContext db) : ICommandHandler<DeleteLanguageCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteLanguageCommand cmd, CancellationToken ct)
    {
        var entity = await db.Languages.FirstOrDefaultAsync(l => l.Id == cmd.Id, ct)
            ?? throw new KeyNotFoundException("指定的语言不存在。");

        entity.EnsureCanDelete();

        db.Languages.Remove(entity);
        await db.SaveChangesAsync(ct);
        LocalizationDbOperations.InvalidateBundleCache();
        return true;
    }
}

// ---------- 词条管理 CQRS ----------

public sealed record UpsertResourcesCommand(
    string Culture,
    UpsertResourceItem[] Items,
    string Actor) : ICommand<int>;

public sealed record ResetResourceCommand(
    string Culture,
    string ResourceName,
    string Actor) : ICommand<bool>;

public sealed record DeleteResourceCommand(Guid Id) : ICommand<bool>;

public sealed record SyncBuiltInResourcesCommand() : ICommand<int>;

public sealed record ImportJsonResourcesCommand(
    string Culture,
    string? ModuleId,
    Dictionary<string, string> Entries,
    bool OverwriteTouched,
    string Actor) : ICommand<int>;

public sealed record ImportXmlResourcesCommand(
    string Culture,
    string? ModuleId,
    string XmlContent,
    bool OverwriteTouched,
    string Actor) : ICommand<int>;

public sealed record ImportResourcesCommand(
    string Culture,
    string? ModuleId,
    string Format,
    string Content,
    bool OverwriteTouched,
    string Actor) : ICommand<int>;

public sealed class UpsertResourcesHandler(ILocalizationDbContext db) : ICommandHandler<UpsertResourcesCommand, int>
{
    public async Task<int> HandleAsync(UpsertResourcesCommand cmd, CancellationToken ct)
    {
        if (cmd.Items.Length == 0) return 0;

        var lang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Culture.ToLower() == cmd.Culture.Trim().ToLower(), ct)
            ?? throw new DomainRuleException($"未找到语言 {cmd.Culture}。");

        var existing = await db.Resources
            .Where(r => r.LanguageId == lang.Id)
            .ToDictionaryAsync(r => r.ResourceName, StringComparer.OrdinalIgnoreCase, ct);

        var now = DateTime.UtcNow;
        foreach (var item in cmd.Items)
        {
            var key = (item.ResourceName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(key)) continue;

            var mod = string.IsNullOrWhiteSpace(item.ModuleId) ? "core" : item.ModuleId.Trim();
            var val = item.ResourceValue ?? "";

            if (existing.TryGetValue(key, out var rec))
            {
                rec.UpdateValue(val, cmd.Actor, mod, now);
            }
            else
            {
                var created = LocaleStringResource.Create(
                    lang.Id, mod, key, val,
                    isFromModule: false, isTouched: true, updatedBy: cmd.Actor, now: now);
                db.Resources.Add(created);
                existing[key] = created;
            }
        }

        await db.SaveChangesAsync(ct);
        LocalizationDbOperations.InvalidateBundleCache();
        return cmd.Items.Length;
    }
}

public sealed class ResetResourceHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : ICommandHandler<ResetResourceCommand, bool>
{
    public async Task<bool> HandleAsync(ResetResourceCommand cmd, CancellationToken ct)
    {
        var lang = await db.Languages.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Culture.ToLower() == cmd.Culture.Trim().ToLower(), ct)
            ?? throw new DomainRuleException($"未找到语言 {cmd.Culture}。");

        var trimmedName = cmd.ResourceName.Trim();
        var rec = await db.Resources
            .FirstOrDefaultAsync(r => r.LanguageId == lang.Id && r.ResourceName.ToLower() == trimmedName.ToLower(), ct);

        var defaultVal = builtIn.TryGetDefaultValue(lang.Culture, trimmedName);
        if (defaultVal is not null)
        {
            if (rec is not null)
            {
                rec.ResetValue(defaultVal, cmd.Actor);
            }
            else
            {
                var seed = builtIn.CoreEntries.FirstOrDefault(e =>
                    string.Equals(e.Key, trimmedName, StringComparison.OrdinalIgnoreCase));
                db.Resources.Add(LocaleStringResource.Create(
                    lang.Id,
                    seed?.ModuleId ?? "core",
                    seed?.Key ?? trimmedName,
                    defaultVal,
                    isFromModule: true,
                    isTouched: false,
                    updatedBy: cmd.Actor));
            }
        }
        else if (rec is not null)
        {
            db.Resources.Remove(rec);
        }

        await db.SaveChangesAsync(ct);
        LocalizationDbOperations.InvalidateBundleCache();
        return true;
    }
}

public sealed class DeleteResourceHandler(ILocalizationDbContext db) : ICommandHandler<DeleteResourceCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteResourceCommand cmd, CancellationToken ct)
    {
        var rec = await db.Resources.FirstOrDefaultAsync(r => r.Id == cmd.Id, ct);
        if (rec is null) return true;
        db.Resources.Remove(rec);
        await db.SaveChangesAsync(ct);
        LocalizationDbOperations.InvalidateBundleCache();
        return true;
    }
}

public sealed class SyncBuiltInResourcesHandler(
    ILocalizationDbContext db,
    IBuiltInLocalizationProvider builtIn) : ICommandHandler<SyncBuiltInResourcesCommand, int>
{
    public Task<int> HandleAsync(SyncBuiltInResourcesCommand cmd, CancellationToken ct) =>
        db.SyncBuiltInAsync(builtIn, ct);
}

public sealed class ImportJsonResourcesHandler(ILocalizationDbContext db) : ICommandHandler<ImportJsonResourcesCommand, int>
{
    public Task<int> HandleAsync(ImportJsonResourcesCommand cmd, CancellationToken ct) =>
        db.ImportDictionaryAsync(cmd.Culture, cmd.ModuleId, cmd.Entries, cmd.OverwriteTouched, cmd.Actor, ct);
}

public sealed class ImportXmlResourcesHandler(ILocalizationDbContext db) : ICommandHandler<ImportXmlResourcesCommand, int>
{
    public Task<int> HandleAsync(ImportXmlResourcesCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.XmlContent))
            throw new DomainRuleException("XML 内容不能为空。");

        XDocument doc;
        try
        {
            doc = XDocument.Parse(cmd.XmlContent);
        }
        catch (Exception ex)
        {
            throw new DomainRuleException($"XML 格式无效：{ex.Message}");
        }

        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in doc.Descendants("LocaleResource"))
        {
            var name = el.Attribute("Name")?.Value?.Trim();
            var value = el.Element("Value")?.Value ?? "";
            if (!string.IsNullOrWhiteSpace(name))
                dict[name] = value;
        }

        if (dict.Count == 0)
            throw new DomainRuleException("未在 XML 中解析到任何 <LocaleResource Name=\"...\"> 词条。");

        return db.ImportDictionaryAsync(cmd.Culture, cmd.ModuleId, dict, cmd.OverwriteTouched, cmd.Actor, ct);
    }
}

public sealed class ImportResourcesHandler(ILocalizationDbContext db) : ICommandHandler<ImportResourcesCommand, int>
{
    public Task<int> HandleAsync(ImportResourcesCommand cmd, CancellationToken ct)
    {
        if (string.Equals(cmd.Format, "xml", StringComparison.OrdinalIgnoreCase))
        {
            return new ImportXmlResourcesHandler(db).HandleAsync(
                new ImportXmlResourcesCommand(cmd.Culture, cmd.ModuleId, cmd.Content, cmd.OverwriteTouched, cmd.Actor), ct);
        }

        Dictionary<string, string>? dict;
        try
        {
            dict = JsonSerializer.Deserialize<Dictionary<string, string>>(cmd.Content);
        }
        catch (JsonException ex)
        {
            throw new DomainRuleException($"JSON 格式无效：{ex.Message}");
        }

        if (dict is null || dict.Count == 0)
            throw new DomainRuleException("JSON 中未包含有效词条键值对");

        return db.ImportDictionaryAsync(cmd.Culture, cmd.ModuleId, dict, cmd.OverwriteTouched, cmd.Actor, ct);
    }
}
