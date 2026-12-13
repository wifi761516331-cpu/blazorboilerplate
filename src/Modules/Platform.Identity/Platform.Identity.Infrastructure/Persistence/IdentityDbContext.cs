using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Application;
using Platform.Identity.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Infrastructure;

/// <summary>
/// 身份模块独立 EF Core DbContext（纯正 .NET DDD：直接映射 Domain 聚合根与实体，无额外 Record 映射层）。
/// SQLite 模式使用独立库文件 identity.db，采用无外键策略（ADR-0003）。
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, IDispatcher? dispatcher = null, IHttpContextAccessor? httpAccessor = null, DbContextTransactionRegistry? registry = null)
    : ModuleDbContextBase(options, dispatcher, httpAccessor, registry), IIdentityDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<OrganizationUnit> OrganizationUnits => Set<OrganizationUnit>();
    public DbSet<UserOrganization> UserOrganizations => Set<UserOrganization>();
    public DbSet<OrganizationPermission> OrganizationPermissions => Set<OrganizationPermission>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("IdentityUsers");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Ignore(x => x.RoleIds);
            e.Property(x => x.Email).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Email).IsUnique().HasFilter("[IsDeleted] = 0");
            e.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            e.HasMany(x => x.UserRoles)
                .WithOne()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<UserProfile>(e =>
        {
            e.ToTable("IdentityUserProfiles");
            e.HasKey(x => x.UserId);
            e.Property(x => x.AvatarUrl).HasMaxLength(300);
            e.Property(x => x.Signature).HasMaxLength(300);
            e.Property(x => x.Country).HasMaxLength(64);
            e.Property(x => x.Address).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.BackupEmail).HasMaxLength(200);
            e.Property(x => x.SecurityQuestion).HasMaxLength(200);
            e.Property(x => x.SecurityAnswerHash).HasMaxLength(500);
            e.Property(x => x.MfaSecret).HasMaxLength(128);
            e.Property(x => x.ExternalBindingsJson).HasMaxLength(4000);
        });

        modelBuilder.Entity<OrganizationUnit>(e =>
        {
            e.ToTable("IdentityOrganizationUnits");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Property(x => x.Code).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasIndex(x => x.ParentId);
        });

        modelBuilder.Entity<UserOrganization>(e =>
        {
            e.ToTable("IdentityUserOrganizations");
            e.HasKey(x => new { x.UserId, x.OrganizationId });
            e.Property(x => x.Position).HasMaxLength(100);
            e.HasIndex(x => x.OrganizationId);
        });

        modelBuilder.Entity<Role>(e =>
        {
            e.ToTable("IdentityRoles");
            e.HasKey(x => x.Id);
            e.Ignore(x => x.DomainEvents);
            e.Ignore(x => x.Permissions);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasMany(x => x.RolePermissions)
                .WithOne()
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasMany(x => x.UserRoles)
                .WithOne(x => x.Role)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<UserRole>(e =>
        {
            e.ToTable("IdentityUserRoles");
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.HasIndex(x => x.RoleId);
        });

        modelBuilder.Entity<RolePermission>(e =>
        {
            e.ToTable("IdentityRolePermissions");
            e.HasKey(x => new { x.RoleId, x.Permission });
            e.Property(x => x.Permission).HasMaxLength(100);
            e.HasIndex(x => x.Permission);
        });

        modelBuilder.Entity<OrganizationPermission>(e =>
        {
            e.ToTable("IdentityOrganizationPermissions");
            e.HasKey(x => new { x.OrganizationId, x.Permission });
            e.Property(x => x.Permission).HasMaxLength(100);
            e.HasIndex(x => x.Permission);
        });
            base.OnModelCreating(modelBuilder);
    }
}
