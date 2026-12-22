using Microsoft.EntityFrameworkCore;
using Platform.Identity.Application;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Infrastructure;

/// <summary>IdentityDbContext 扩展方法：标准 EF Core 迁移与幂等种子。</summary>
public static class IdentityDbContextExtensions
{
    public static async Task EnsureSchemaAndSeedAsync(
        this IdentityDbContext db,
        PlatformDbContext platformDb,
        IPermissionCatalog permissionCatalog,
        SetupService? setupService = null,
        CancellationToken ct = default)
    {
        await db.Database.EnsureSchemaAsync(ct);

        var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Administrators", ct);
        if (adminRole is null)
        {
            var allPerms = permissionCatalog.AllKeys.Count > 0
                ? (IEnumerable<string>)permissionCatalog.AllKeys
                : ["*"];
            adminRole = Role.Create("Administrators", "内置超级管理员角色，拥有全站权限", allPerms, isSystem: true);
            adminRole.ClearEvents();
            db.Roles.Add(adminRole);
            foreach (var perm in adminRole.Permissions)
                db.RolePermissions.Add(RolePermission.Create(adminRole.Id, perm));
            await db.SaveChangesAsync(ct);
        }

        await platformDb.Database.EnsureSchemaAsync(ct);
        var adminEmail = (await platformDb.Settings
            .Where(s => s.Key == "Platform.AdminEmail")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct) ?? "").Trim().ToLowerInvariant();
        var pendingPassword = await platformDb.Settings
            .Where(s => s.Key == "Platform.AdminPassword")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(pendingPassword))
        {
            platformDb.Settings.RemoveRange(platformDb.Settings.Where(s => s.Key == "Platform.AdminPassword"));
            await platformDb.SaveChangesAsync(ct);
        }

        var hasUsers = await db.Users.AnyAsync(ct);
        if (!hasUsers || !string.IsNullOrWhiteSpace(pendingPassword))
        {
            if (string.IsNullOrWhiteSpace(adminEmail))
            {
                var setup = setupService?.GetState();
                if (setup is { Installed: true })
                    adminEmail = (setup.AdminEmail ?? "").Trim().ToLowerInvariant();
            }

            adminEmail = string.IsNullOrWhiteSpace(adminEmail) ? "admin@local" : adminEmail;
            var adminPassword = string.IsNullOrWhiteSpace(pendingPassword) ? "admin123" : pendingPassword;

            var existingAdmin = await db.Users.FirstOrDefaultAsync(u => u.Email == adminEmail, ct);
            if (existingAdmin is null)
            {
                var admin = User.Create(adminEmail, "系统管理员", PasswordHasher.Hash(adminPassword));
                admin.ClearEvents();
                db.Users.Add(admin);
                db.UserRoles.Add(UserRole.Create(admin.Id, adminRole.Id));
            }
            else
            {
                existingAdmin.ResetPassword(PasswordHasher.Hash(adminPassword));
                existingAdmin.Update(existingAdmin.DisplayName, isActive: true);
                if (!await db.UserRoles.AnyAsync(ur => ur.UserId == existingAdmin.Id && ur.RoleId == adminRole.Id, ct))
                    db.UserRoles.Add(UserRole.Create(existingAdmin.Id, adminRole.Id));
            }
            await db.SaveChangesAsync(ct);
        }

        if (!await db.OrganizationUnits.AnyAsync(ct))
        {
            var rootOrg = OrganizationUnit.Create(null, "ROOT", "轻搭科技", "平台默认根组织", 0);
            var rdOrg = OrganizationUnit.Create(rootOrg.Id, "RD-CENTER", "研发中心", "核心架构与业务模块研发团队", 10);
            var uxOrg = OrganizationUnit.Create(rootOrg.Id, "UX-TEAM", "产品体验部", "交互设计与前端体验团队", 20);
            var opsOrg = OrganizationUnit.Create(rootOrg.Id, "OPS-SEC", "运维安全部", "系统运维、权限治理与安全审计", 30);
            db.OrganizationUnits.AddRange(rootOrg, rdOrg, uxOrg, opsOrg);

            var firstAdmin = await db.Users.OrderBy(u => u.CreatedAtUtc).FirstOrDefaultAsync(ct);
            if (firstAdmin is not null)
            {
                db.UserOrganizations.AddRange(
                    UserOrganization.Create(firstAdmin.Id, rdOrg.Id, "架构负责人", isPrimary: true),
                    UserOrganization.Create(firstAdmin.Id, opsOrg.Id, "平台管理员", isPrimary: false));
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
