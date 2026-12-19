using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Organization;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>
/// 组织数据隔离机制测试：验证 ModuleDbContextBase 的单一 HasQueryFilter（软删除 AND 组织）
/// 与 AuditSaveChangesInterceptor 的组织归属注入。
/// </summary>
public class OrganizationIsolationTests
{
    private sealed class TestEntity : ISoftDeletableEntity, IAuditableEntity, IOrganizationOwned
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public Guid OrganizationId { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public string? CreatedBy { get; set; }
        public DateTimeOffset? ModifiedAtUtc { get; set; }
        public string? ModifiedBy { get; set; }
        public bool IsDeleted { get; set; }
        public DateTimeOffset? DeletedAtUtc { get; set; }
        public string? DeletedBy { get; set; }
    }

    private sealed class TestDbContext(
        DbContextOptions<TestDbContext> options,
        IOrganizationContext? orgContext = null,
        ICurrentUser? currentUser = null)
        : ModuleDbContextBase(options, organizationContext: orgContext, currentUser: currentUser)
    {
        public DbSet<TestEntity> Items => Set<TestEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestEntity>().HasKey(x => x.Id);
            base.OnModelCreating(modelBuilder);
        }
    }

    private sealed class FakeOrgContext(Guid? current, IReadOnlyCollection<Guid> visible, bool bypassed = false)
        : IOrganizationContext
    {
        public Guid? CurrentOrganizationId => current;
        public IReadOnlyCollection<Guid> VisibleOrganizationIds => visible;
        public bool IsBypassed => bypassed;
    }

    private sealed class FakeUser(string id, string name) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => id;
        public string UserName => name;
        public string? Email => null;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
        public bool HasPermission(string permission) => false;
    }

    private static DbContextOptions<TestDbContext> NewOptions()
    {
        var root = Guid.NewGuid().ToString("N") + "_" + Guid.NewGuid().ToString("N");
        return new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite($"Data Source=file:{root}?mode=memory&cache=shared")
            .Options;
    }

    [Fact]
    public async Task Added_InjectsCurrentOrganization()
    {
        var org = Guid.NewGuid();
        var options = NewOptions();
        await using (var seed = new TestDbContext(options, new FakeOrgContext(org, [org])))
        {
            await seed.Database.EnsureCreatedAsync();
            seed.Items.Add(new TestEntity { Name = "a" }); // OrganizationId 保持默认 => 应被注入
            await seed.SaveChangesAsync();
        }

        await using var check = new TestDbContext(options, new FakeOrgContext(org, [org]));
        var item = await check.Items.AsNoTracking().SingleAsync();
        Assert.Equal(org, item.OrganizationId);
    }

    [Fact]
    public async Task QueryFilter_OnlyReturnsVisibleOrganizations()
    {
        var root = Guid.NewGuid();
        var child = Guid.NewGuid();
        var other = Guid.NewGuid();
        var options = NewOptions();

        await using (var seed = new TestDbContext(options))
        {
            await seed.Database.EnsureCreatedAsync();
            seed.Items.AddRange(
                new TestEntity { Name = "root", OrganizationId = root },
                new TestEntity { Name = "child", OrganizationId = child },
                new TestEntity { Name = "other", OrganizationId = other });
            await seed.SaveChangesAsync();
        }

        // 上级组织可见 root + child，不可见 other
        await using var ctx = new TestDbContext(options, new FakeOrgContext(root, [root, child]));
        var names = await ctx.Items.AsNoTracking().Select(x => x.Name).OrderBy(x => x).ToArrayAsync();
        Assert.Equal(new[] { "child", "root" }, names);
    }

    [Fact]
    public async Task QueryFilter_CombinesSoftDeleteAndOrganization()
    {
        var org = Guid.NewGuid();
        var other = Guid.NewGuid();
        var options = NewOptions();

        await using (var seed = new TestDbContext(options))
        {
            await seed.Database.EnsureCreatedAsync();
            var visible = new TestEntity { Name = "visible", OrganizationId = org };
            var deleted = new TestEntity { Name = "deleted", OrganizationId = org, IsDeleted = true };
            var foreign = new TestEntity { Name = "foreign", OrganizationId = other };
            seed.Items.AddRange(visible, deleted, foreign);
            await seed.SaveChangesAsync();
        }

        await using var ctx = new TestDbContext(options, new FakeOrgContext(org, [org]));
        var names = await ctx.Items.AsNoTracking().Select(x => x.Name).ToArrayAsync();
        Assert.Equal(new[] { "visible" }, names);
    }

    [Fact]
    public async Task QueryFilter_BypassSeesAll()
    {
        var org = Guid.NewGuid();
        var other = Guid.NewGuid();
        var options = NewOptions();

        await using (var seed = new TestDbContext(options))
        {
            await seed.Database.EnsureCreatedAsync();
            seed.Items.AddRange(
                new TestEntity { Name = "a", OrganizationId = org },
                new TestEntity { Name = "b", OrganizationId = other });
            await seed.SaveChangesAsync();
        }

        await using var ctx = new TestDbContext(options, new FakeOrgContext(org, [org], bypassed: true));
        var count = await ctx.Items.AsNoTracking().CountAsync();
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task QueryFilter_NoOrgUserSeesOnlyOwnCreated()
    {
        var options = NewOptions();
        var alice = new FakeUser(Guid.NewGuid().ToString(), "alice");
        var bob = new FakeUser(Guid.NewGuid().ToString(), "bob");

        await using (var seed = new TestDbContext(options))
        {
            await seed.Database.EnsureCreatedAsync();
            seed.Items.AddRange(
                new TestEntity { Name = "alice-owned", CreatedBy = "alice" },
                new TestEntity { Name = "bob-owned", CreatedBy = "bob" });
            await seed.SaveChangesAsync();
        }

        // 无组织用户（CurrentOrganizationId=null, VisibleIds 空）→ 只看 CreatedBy == 自己
        await using var ctx = new TestDbContext(options,
            new FakeOrgContext(null, []), alice);
        var names = await ctx.Items.AsNoTracking().Select(x => x.Name).ToArrayAsync();
        Assert.Equal(new[] { "alice-owned" }, names);
    }
}
