using Mapster;
using Platform.Identity.Domain;

namespace Platform.Identity.Application;

/// <summary>身份模块运行时热配置（供前端密码输入框动态显示最小长度）。</summary>
public sealed record IdentityConfigDto(int PasswordMinLength);

/// <summary>用户 DTO（OData 查询投影；可属性绑定类，EF 投影不能用 record 位置构造）。</summary>
public sealed class UserDto
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string[] Roles { get; set; } = [];
}

/// <summary>角色 DTO（OData 查询投影）。</summary>
public sealed class RoleDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsSystem { get; set; }
    public int UserCount { get; set; }
    public string[] Permissions { get; set; } = [];
}

/// <summary>身份模块 OData / EF Core 投影配置。</summary>
public static class IdentityProjections
{
    public static readonly TypeAdapterConfig Config = BuildConfig();

    private static TypeAdapterConfig BuildConfig()
    {
        var config = new TypeAdapterConfig();
        config.NewConfig<User, UserDto>()
            .Map(dest => dest.Roles, src => src.UserRoles.Select(ur => ur.Role.Name).ToArray());
        config.NewConfig<Role, RoleDto>()
            .Map(dest => dest.Permissions, src => src.RolePermissions.Select(p => p.Permission).ToArray())
            .Map(dest => dest.UserCount, src => src.UserRoles.Count);
        return config;
    }
}
