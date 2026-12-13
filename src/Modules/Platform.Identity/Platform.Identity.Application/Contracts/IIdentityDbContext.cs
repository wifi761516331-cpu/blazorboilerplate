using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;

namespace Platform.Identity.Application;

/// <summary>
/// 身份模块 DbContext 抽象（Clean Architecture 依赖倒置：Application / Controllers 仅依赖此接口）。
/// </summary>
public interface IIdentityDbContext
{
    DbSet<User> Users { get; }
    DbSet<UserProfile> UserProfiles { get; }
    DbSet<OrganizationUnit> OrganizationUnits { get; }
    DbSet<UserOrganization> UserOrganizations { get; }
    DbSet<OrganizationPermission> OrganizationPermissions { get; }
    DbSet<Role> Roles { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
