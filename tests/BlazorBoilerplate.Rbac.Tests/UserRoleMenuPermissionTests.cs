using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Identity;
using Platform.Identity.Application;
using Platform.Identity.Controllers;
using Platform.Identity.Domain;
using Platform.Identity.Infrastructure;
using Platform.Menus.Domain;
using Platform.Menus.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Host.Web.Services;
using BlazorBoilerplate.Persistence;
using Xunit;

namespace BlazorBoilerplate.Rbac.Tests;

/// <summary>
/// 端到端集成测试（隔离临时 SQLite 库）：
/// 覆盖「首装初始化 → 用户 → 角色 → 部门权限 → 菜单与按钮权限树 → 后端 RequirePermission 守卫 → 前端页面与按钮权限过滤」全链路。
/// </summary>
public sealed class UserRoleMenuPermissionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SetupService _setup;
    private readonly FakePermissionCatalog _catalog;
    private readonly JwtTokenService _jwt;

    public UserRoleMenuPermissionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "sf-rbac-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BlazorBoilerplate:DataDirectory"] = _tempDir
            })
            .Build();

        _setup = new SetupService(config, NullLogger<SetupService>.Instance);
        _catalog = new FakePermissionCatalog(
        [
            new("Identity.Users.Read", "查看用户", "用户与权限"),
            new("Identity.Users.Create", "创建用户", "用户与权限"),
            new("Identity.Users.Update", "编辑用户", "用户与权限"),
            new("Identity.Users.Delete", "删除用户", "用户与权限"),
            new("Identity.Roles.Read", "查看角色", "用户与权限"),
            new("Identity.Roles.Update", "编辑角色", "用户与权限"),
            new("Identity.Organizations.Read", "查看组织", "用户与权限"),
            new("Identity.Organizations.AssignMembers", "管理成员", "用户与权限"),
            new("Identity.Organizations.AssignPermissions", "分配部门权限", "用户与权限"),
            new("Menus.Read", "查看菜单", "菜单管理"),
            new("Menus.Manage", "管理菜单", "菜单管理"),
            new("Files.Read", "查看文件", "文件管理"),
            new("Modules.Manage", "模块装卸", "平台管理"),
        ]);

        _jwt = new JwtTokenService(_tempDir);
    }

    private PlatformDbContext CreatePlatformDb() =>
        new(DbOptionsFactory.Create("sqlite", "", _tempDir));

    private IdentityDbContext CreateIdentityDb() =>
        new(DbOptionsFactory.Create<IdentityDbContext>("sqlite", "", _tempDir, "identity.db"));

    private MenuDbContext CreateMenuDb() =>
        new(DbOptionsFactory.Create<MenuDbContext>("sqlite", "", _tempDir, "menus.db"));

    private ServiceProvider BuildIdentityServices(IdentityDbContext db, PlatformDbContext? platformDb = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(PlatformIdentityModule).Assembly, typeof(IIdentityDbContext).Assembly);
        services.AddSingleton<IIdentityDbContext>(db);
        if (platformDb is not null)
            services.AddSingleton<IPlatformDbContext>(platformDb);
        services.AddSingleton(_jwt);
        services.AddSingleton<IPermissionCatalog>(_catalog);
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { /* 临时目录清理容错 */ }
    }

    [Fact]
    public async Task FirstRunSetup_SeedsCustomAdminCredentials_AndSupportsReSetup()
    {
        var state = await _setup.CompleteAsync(new SetupState
        {
            Provider = "sqlite",
            ConnectionString = "",
            AdminEmail = "  Boss@Company.COM ",
            AdminPassword = "MySecret#2026"
        });

        Assert.True(state.Installed);
        Assert.Equal("boss@company.com", state.AdminEmail);
        Assert.Equal("", state.AdminPassword);

        await SeedIdentityAsync();

        await using (var db = CreateIdentityDb())
        {
            var admin = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == "boss@company.com");
            Assert.NotNull(admin);
            Assert.True(admin!.IsActive);
            Assert.True(PasswordHasher.Verify("MySecret#2026", admin.PasswordHash));
            Assert.False(PasswordHasher.Verify("admin123", admin.PasswordHash));
        }

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            var loginData = AssertOkData(await auth.Login(new AuthController.LoginInput("Boss@Company.COM", "MySecret#2026"), default));
            Assert.Contains("Administrators", loginData.Roles);
            Assert.Contains("Identity.Users.Read", loginData.Permissions);
            Assert.Contains("Modules.Manage", loginData.Permissions);

            AssertFailStatus(await auth.Login(new AuthController.LoginInput("boss@company.com", "wrong-pass"), default), StatusCodes.Status401Unauthorized);
        }

        await _setup.CompleteAsync(new SetupState
        {
            Provider = "sqlite",
            ConnectionString = "",
            AdminEmail = "boss@company.com",
            AdminPassword = "NewPassword#999"
        });
        await SeedIdentityAsync();

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            var okAfterReSetup = AssertOkData(await auth.Login(new AuthController.LoginInput("boss@company.com", "NewPassword#999"), default));
            Assert.Equal("boss@company.com", okAfterReSetup.Email);
        }
    }

    [Fact]
    public async Task DisabledUser_CannotLogin_AndCannotRefreshToken()
    {
        await SeedDefaultSetupAsync();

        Guid userId;
        await using (var db = CreateIdentityDb())
        {
            var role = Role.Create("Viewer", "只读角色", ["Menus.Read"]);
            db.Roles.Add(role);
            db.RolePermissions.Add(RolePermission.Create(role.Id, "Menus.Read"));

            var user = User.Create("viewer@company.com", "只读用户", PasswordHasher.Hash("Pass1234"));
            db.Users.Add(user);
            db.UserRoles.Add(UserRole.Create(user.Id, role.Id));
            await db.SaveChangesAsync();
            userId = user.Id;
        }

        AuthController.LoginResult tokens;
        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            tokens = AssertOkData(await auth.Login(new AuthController.LoginInput("viewer@company.com", "Pass1234"), default));
        }

        await using (var db = CreateIdentityDb())
        {
            var user = await db.Users.FirstAsync(u => u.Id == userId);
            user.Update("只读用户", isActive: false);
            await db.SaveChangesAsync();
        }

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var reloaded = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == "viewer@company.com");
            Assert.NotNull(reloaded);
            Assert.False(reloaded!.IsActive);

            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            AssertFailStatus(await auth.Login(new AuthController.LoginInput("viewer@company.com", "Pass1234"), default), StatusCodes.Status401Unauthorized);
            AssertFailStatus(await auth.Refresh(new AuthController.RefreshInput(tokens.RefreshToken), default), StatusCodes.Status401Unauthorized);
        }
    }

    [Fact]
    public async Task RolePermissions_EnforcedByRequirePermissionFilter_AndUpdatedOnRefresh()
    {
        await SeedDefaultSetupAsync();

        Guid roleId;
        await using (var db = CreateIdentityDb())
        {
            var role = Role.Create("Editor", "内容编辑", ["Menus.Read", "Files.Read"]);
            db.Roles.Add(role);
            foreach (var p in role.Permissions)
                db.RolePermissions.Add(RolePermission.Create(role.Id, p));

            var user = User.Create("editor@company.com", "编辑员", PasswordHasher.Hash("Edit1234"));
            db.Users.Add(user);
            db.UserRoles.Add(UserRole.Create(user.Id, role.Id));
            await db.SaveChangesAsync();
            roleId = role.Id;
        }

        AuthController.LoginResult login;
        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            login = AssertOkData(await auth.Login(new AuthController.LoginInput("editor@company.com", "Edit1234"), default));
        }

        Assert.Contains("Menus.Read", login.Permissions);
        Assert.Contains("Files.Read", login.Permissions);
        Assert.DoesNotContain("Menus.Manage", login.Permissions);
        Assert.DoesNotContain("Identity.Users.Delete", login.Permissions);

        var anonPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.Equal(StatusCodes.Status401Unauthorized, await ExecuteFilterAsync(new RequirePermissionAttribute("Menus.Read"), anonPrincipal));

        var editorPrincipal = BuildPrincipal(login);
        Assert.Equal(StatusCodes.Status200OK, await ExecuteFilterAsync(new RequirePermissionAttribute("Menus.Read"), editorPrincipal));
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteFilterAsync(new RequirePermissionAttribute("Menus.Manage"), editorPrincipal));

        await using (var db = CreateIdentityDb())
        {
            await db.RolePermissions.Where(p => p.RoleId == roleId).ExecuteDeleteAsync();
            db.RolePermissions.AddRange(
                RolePermission.Create(roleId, "Menus.Read"),
                RolePermission.Create(roleId, "Menus.Manage"));
            await db.SaveChangesAsync();
        }

        AuthController.LoginResult refreshed;
        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            refreshed = AssertOkData(await auth.Refresh(new AuthController.RefreshInput(login.RefreshToken), default));
        }

        Assert.Contains("Menus.Manage", refreshed.Permissions);
        Assert.DoesNotContain("Files.Read", refreshed.Permissions);

        var refreshedPrincipal = BuildPrincipal(refreshed);
        Assert.Equal(StatusCodes.Status200OK, await ExecuteFilterAsync(new RequirePermissionAttribute("Menus.Manage"), refreshedPrincipal));
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteFilterAsync(new RequirePermissionAttribute("Files.Read"), refreshedPrincipal));
    }

    [Fact]
    public async Task OrganizationPermissions_GrantedToMembers_AndRevokedOnRemovalOrUpdate()
    {
        await SeedDefaultSetupAsync();

        Guid orgId;
        Guid userId;
        await using (var db = CreateIdentityDb())
        {
            var org = OrganizationUnit.Create(null, "DEPT-QA", "质量保障部", "测试与质量保障", 50);
            db.OrganizationUnits.Add(org);

            var user = User.Create("qa@company.com", "测试工程师", PasswordHasher.Hash("QaPass123"));
            db.Users.Add(user);
            db.UserOrganizations.Add(UserOrganization.Create(user.Id, org.Id, "QA", isPrimary: true));
            await db.SaveChangesAsync();

            orgId = org.Id;
            userId = user.Id;
        }

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var ctrl = new OrganizationsController(sp.GetRequiredService<IDispatcher>());
            var saved = AssertOkData(await ctrl.ReplacePermissions(orgId, new OrganizationsController.AssignPermissionsInput(["Files.Read", "Menus.Read"]), default));
            Assert.Equal(2, saved.Length);
        }

        AuthController.LoginResult login;
        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            login = AssertOkData(await auth.Login(new AuthController.LoginInput("qa@company.com", "QaPass123"), default));
        }

        Assert.Empty(login.Roles);
        Assert.Contains("Files.Read", login.Permissions);
        Assert.Contains("Menus.Read", login.Permissions);
        Assert.DoesNotContain("Menus.Manage", login.Permissions);

        var memberPrincipal = BuildPrincipal(login);
        Assert.Equal(StatusCodes.Status200OK, await ExecuteFilterAsync(new RequirePermissionAttribute("Files.Read"), memberPrincipal));
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteFilterAsync(new RequirePermissionAttribute("Menus.Manage"), memberPrincipal));

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var ctrl = new OrganizationsController(sp.GetRequiredService<IDispatcher>());
            AssertOkData(await ctrl.ReplacePermissions(orgId, new OrganizationsController.AssignPermissionsInput(["Menus.Manage"]), default));
        }

        AuthController.LoginResult refreshed;
        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            refreshed = AssertOkData(await auth.Refresh(new AuthController.RefreshInput(login.RefreshToken), default));
        }

        Assert.Contains("Menus.Manage", refreshed.Permissions);
        Assert.DoesNotContain("Files.Read", refreshed.Permissions);

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var ctrl = new OrganizationsController(sp.GetRequiredService<IDispatcher>());
            AssertOk(await ctrl.RemoveMember(orgId, userId, default));
        }

        await using (var db = CreateIdentityDb())
        using (var sp = BuildIdentityServices(db))
        {
            var auth = new AuthController(sp.GetRequiredService<IDispatcher>());
            var afterRemove = AssertOkData(await auth.Refresh(new AuthController.RefreshInput(refreshed.RefreshToken), default));
            Assert.DoesNotContain("Menus.Manage", afterRemove.Permissions);
        }
    }

    [Fact]
    public async Task InitialAdminAndSystemRole_ProtectedAgainstDeletionOrDemotion()
    {
        await SeedDefaultSetupAsync();

        Guid adminId;
        Guid adminRoleId;
        await using (var db = CreateIdentityDb())
        {
            var admin = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == "admin@test.local");
            Assert.NotNull(admin);
            adminId = admin!.Id;

            var adminRole = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Name == "Administrators");
            Assert.NotNull(adminRole);
            adminRoleId = adminRole!.Id;
        }

        await using (var db = CreateIdentityDb())
        await using (var platformDb = CreatePlatformDb())
        {
            var deleteUserHandler = new DeleteUserHandler(db, platformDb);
            await Assert.ThrowsAsync<DomainRuleException>(() =>
                deleteUserHandler.HandleAsync(new DeleteUserCommand(adminId), default));
        }

        await using (var db = CreateIdentityDb())
        await using (var platformDb = CreatePlatformDb())
        {
            var updateUserHandler = new UpdateUserHandler(db, platformDb);
            await Assert.ThrowsAsync<DomainRuleException>(() =>
                updateUserHandler.HandleAsync(new UpdateUserCommand(adminId, "系统管理员", IsActive: true, RoleIds: []), default));
            await Assert.ThrowsAsync<DomainRuleException>(() =>
                updateUserHandler.HandleAsync(new UpdateUserCommand(adminId, "系统管理员", IsActive: false, RoleIds: [adminRoleId]), default));
        }

        await using (var db = CreateIdentityDb())
        {
            var deleteRoleHandler = new DeleteRoleHandler(db);
            await Assert.ThrowsAsync<DomainRuleException>(() =>
                deleteRoleHandler.HandleAsync(new DeleteRoleCommand(adminRoleId), default));
        }
    }

    [Fact]
    public async Task MenuSync_CreatesButtonPermissions_AndWebGuardsFilterCorrectly()
    {
        await using (var db = CreateMenuDb())
        {
            await db.SyncModuleMenusAsync(
                "identity",
                [
                    new ManifestMenuItem
                    {
                        SystemName = "users",
                        Title = "用户管理",
                        Path = "/users",
                        Icon = "users",
                        Permission = "Identity.Users.Read",
                        Group = "用户与权限",
                        DisplayOrder = 0
                    }
                ],
                moduleOrder: 20,
                permissionCatalog: _catalog.Descriptors);

            var menu = await db.Menus.AsNoTracking().FirstOrDefaultAsync(m => m.SystemName == MenuDbContextExtensions.AdminSidebarName);
            Assert.NotNull(menu);
            var items = await db.Items.AsNoTracking().Where(i => i.MenuId == menu!.Id).ToListAsync();

            var header = Assert.Single(items, i => i.LinkType == MenuItemLinkType.Header && i.Title == "用户与权限");
            var usersRoute = Assert.Single(items, i => i.LinkType == MenuItemLinkType.Route && i.LinkTarget == "/users");
            Assert.Equal(header.Id, usersRoute.ParentItemId);

            var buttons = items.Where(i => i.LinkType == MenuItemLinkType.Button && i.ParentItemId == usersRoute.Id).ToList();
            Assert.Equal(3, buttons.Count);
            Assert.Contains(buttons, b => b.Permission == "Identity.Users.Create");
            Assert.Contains(buttons, b => b.Permission == "Identity.Users.Update");
            Assert.Contains(buttons, b => b.Permission == "Identity.Users.Delete");

            var pagePerms = new DynamicPagePermissions();
            pagePerms.AddRules("Platform.Identity.Web", [new PagePermissionRule("/users", "Identity.Users.Read")]);
            pagePerms.AddRules("Platform.Menus.Web", [new PagePermissionRule("/menus", "Menus.Read")]);

            Assert.True(pagePerms.TryGet("/menus/123", out var menuPerm));
            Assert.Equal("Menus.Read", menuPerm);

            var readOnlyUser = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Email, "reader@company.com"), new Claim("perm", "Identity.Users.Read")], "test"));
            Assert.True(pagePerms.TryGet("/users", out var usersPerm) && readOnlyUser.HasPermission(usersPerm));
            Assert.False(readOnlyUser.HasPermission(menuPerm));
            Assert.False(readOnlyUser.HasPermission("Identity.Users.Create"));
            Assert.False(readOnlyUser.HasPermission("Identity.Users.Delete"));

            await db.RemoveModuleMenusAsync("identity");
            var afterRemove = await db.Items.AsNoTracking().Where(i => i.MenuId == menu!.Id).ToListAsync();
            Assert.Empty(afterRemove);
        }
    }

    private static T AssertOkData<T>(ActionResult<ApiResult<T>> actionResult)
    {
        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var wrapped = Assert.IsType<ApiResult<T>>(ok.Value);
        Assert.True(wrapped.Success);
        Assert.NotNull(wrapped.Data);
        return wrapped.Data!;
    }

    private static void AssertOk(ActionResult<ApiResult> actionResult)
    {
        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var wrapped = Assert.IsType<ApiResult>(ok.Value);
        Assert.True(wrapped.Success);
    }

    private static void AssertFailStatus<T>(ActionResult<ApiResult<T>> actionResult, int expectedStatus)
    {
        var obj = Assert.IsType<ObjectResult>(actionResult.Result);
        Assert.Equal(expectedStatus, obj.StatusCode);
        var wrapped = Assert.IsType<ApiResult<T>>(obj.Value);
        Assert.False(wrapped.Success);
    }

    private async Task SeedDefaultSetupAsync()
    {
        await _setup.CompleteAsync(new SetupState
        {
            Provider = "sqlite",
            ConnectionString = "",
            AdminEmail = "admin@test.local",
            AdminPassword = "Admin#123456"
        });
        await SeedIdentityAsync();
    }

    private async Task SeedIdentityAsync()
    {
        await using var db = CreateIdentityDb();
        await using var platformDb = CreatePlatformDb();
        await db.EnsureCreatedAndSeedAsync(platformDb, _catalog, _setup);
    }

    private static ClaimsPrincipal BuildPrincipal(AuthController.LoginResult login)
    {
        var claims = new List<Claim> { new(ClaimTypes.Email, login.Email) };
        claims.AddRange(login.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(login.Permissions.Select(p => new Claim("perm", p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    private static async Task<int> ExecuteFilterAsync(RequirePermissionAttribute attr, ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var executingContext = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controller: null!);
        var executed = false;

        await attr.OnActionExecutionAsync(executingContext, () =>
        {
            executed = true;
            return Task.FromResult(new ActionExecutedContext(actionContext, [], controller: null!));
        });

        if (executed) return StatusCodes.Status200OK;
        return executingContext.Result switch
        {
            UnauthorizedResult => StatusCodes.Status401Unauthorized,
            ObjectResult obj when obj.StatusCode is int code => code,
            StatusCodeResult sc => sc.StatusCode,
            _ => StatusCodes.Status500InternalServerError
        };
    }

    private sealed class FakePermissionCatalog(PermissionDescriptor[] descriptors) : IPermissionCatalog
    {
        public IReadOnlyList<PermissionDescriptor> Descriptors => descriptors;
        public IReadOnlyCollection<string> AllKeys => descriptors.Select(d => d.Key).ToArray();
    }
}
