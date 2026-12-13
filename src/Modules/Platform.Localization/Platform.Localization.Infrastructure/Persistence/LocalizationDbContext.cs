using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Localization.Application;
using Platform.Localization.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Localization.Infrastructure;

public sealed class LocalizationDbContext(
    DbContextOptions<LocalizationDbContext> options,
    IDispatcher? dispatcher = null,
    IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null) : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), ILocalizationDbContext
{
    public DbSet<Language> Languages => Set<Language>();
    public DbSet<LocaleStringResource> Resources => Set<LocaleStringResource>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Language>(e =>
        {
            e.ToTable("LocalizationLanguages");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Property(x => x.Culture).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
            e.Property(x => x.UniqueSeoCode).HasMaxLength(16);
            e.Property(x => x.FlagCode).HasMaxLength(16);
            e.HasIndex(x => x.Culture).IsUnique().HasFilter("[IsDeleted] = 0");
            e.HasIndex(x => x.DisplayOrder);
        });

        modelBuilder.Entity<LocaleStringResource>(e =>
        {
            e.ToTable("LocalizationResources");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Property(x => x.ModuleId).HasMaxLength(64).IsRequired();
            e.Property(x => x.ResourceName).HasMaxLength(256).IsRequired();
            e.Property(x => x.ResourceValue).IsRequired();
            e.Property(x => x.UpdatedBy).HasMaxLength(128);
            e.HasIndex(x => new { x.LanguageId, x.ResourceName }).IsUnique().HasFilter("[IsDeleted] = 0");
            e.HasIndex(x => new { x.LanguageId, x.ModuleId });
            e.HasOne<Language>()
                .WithMany()
                .HasForeignKey(x => x.LanguageId)
                .OnDelete(DeleteBehavior.Cascade);
        });
            base.OnModelCreating(modelBuilder);
    }
}
