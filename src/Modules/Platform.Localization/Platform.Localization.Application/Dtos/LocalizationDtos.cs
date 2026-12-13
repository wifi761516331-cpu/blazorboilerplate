namespace Platform.Localization.Application;

public sealed record BuiltInResourceSeed(string ModuleId, string Key, string ZhCn, string EnUs);

public sealed record LanguageSummaryDto(
    Guid Id,
    string Culture,
    string Name,
    string DisplayName,
    string UniqueSeoCode,
    string FlagCode,
    bool Rtl,
    bool IsDefault,
    bool Published,
    int DisplayOrder,
    int ResourceCount,
    int TouchedCount,
    int BaselineCount,
    DateTimeOffset? ModifiedAtUtc);

public sealed record ResourceItemDto(
    Guid? Id,
    string Culture,
    string ModuleId,
    string ResourceName,
    string ResourceValue,
    string? ReferenceValue,
    bool IsFromModule,
    bool IsTouched,
    bool IsMissing,
    string UpdatedBy,
    DateTimeOffset? ModifiedAtUtc);

public sealed record PagedResourcesDto(
    int Total,
    int MissingTotal,
    int TouchedTotal,
    ResourceItemDto[] Items);

public sealed record UpsertResourceItem(string ModuleId, string ResourceName, string ResourceValue);

public sealed record CultureOptionDto(
    string Culture,
    string Name,
    string DisplayName,
    string UniqueSeoCode,
    string FlagCode,
    bool Rtl);

public sealed record ExportedLocalizationFileDto(
    byte[] Content,
    string ContentType,
    string FileName);
