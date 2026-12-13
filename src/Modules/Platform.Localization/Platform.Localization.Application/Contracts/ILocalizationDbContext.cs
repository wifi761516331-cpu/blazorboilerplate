using Microsoft.EntityFrameworkCore;
using Platform.Localization.Domain;

namespace Platform.Localization.Application;

/// <summary>多语言模块持久化抽象（Application 层依赖倒置契约）。</summary>
public interface ILocalizationDbContext
{
    DbSet<Language> Languages { get; }
    DbSet<LocaleStringResource> Resources { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
