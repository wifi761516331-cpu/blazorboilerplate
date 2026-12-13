using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace BlazorBoilerplate.Rbac.Tests;

/// <summary>
/// DDD 与 Clean Architecture 架构边界守卫测试（程序集级）：
/// 分层以「独立类库项目（程序集）」表达，而非同一项目内的文件夹——因此本守卫直接读取各模块 csproj
/// 的 ProjectReference / PackageReference 验证单向依赖，从编译期结构上杜绝回退：
/// 1) Domain 程序集只可引用平台共享契约（Abstractions / Cqrs），零 EF Core / ASP.NET / 外层模块；
/// 2) Application 程序集可引用 Domain + 平台契约，禁止引用 Infrastructure / 宿主 / 前端；
/// 3) Infrastructure 程序集可引用 Domain + Application + 平台契约，禁止引用宿主 / 前端；
/// 4) 宿主程序集（Controllers/Module/Startup）可引用三层，但禁止引用任何前端 RCL；
/// 5) 前端 RCL 只可引用 UI 契约，禁止反向引用任何后端层；
/// 6) 禁止跨模块程序集引用（模块间只经 ChannelBus 字符串频道通信）；
/// 7) 文本规则：Domain 实体禁止 public setter；禁止 Java 风格 *Record / *Store 包装；
///    禁止重复 RequirePermissionAttribute / MenuAnnouncer；业务文案禁止硬编码 UTC 时间。
/// </summary>
public sealed partial class ArchitectureGuardTests
{
    private static string FindSrcRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src");
            if (Directory.Exists(Path.Combine(candidate, "Modules")))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("未能定位仓库根目录下的 src 目录。");
    }

    private static string FindModulesRoot() => Path.Combine(FindSrcRoot(), "Modules");

    /// <summary>模块 csproj 结构：按后缀识别层，主项目无层后缀。</summary>
    private sealed record ModuleProject(
        string File,
        string Name,
        string? Layer,
        string[] ProjectRefs,
        string[] PackageRefs);

    private static readonly string[] FrameworkContracts =
        ["BlazorBoilerplate.Abstractions", "BlazorBoilerplate.Cqrs", "BlazorBoilerplate.Persistence",
         "BlazorBoilerplate.UI.Abstractions", "BlazorBoilerplate.ModuleRuntime"];

    private static List<ModuleProject> LoadModuleProjects()
    {
        var root = FindModulesRoot();
        var result = new List<ModuleProject>();
        foreach (var file in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file)) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            string? layer = null;
            foreach (var candidate in new[] { "Domain", "Application", "Infrastructure", "Web" })
            {
                if (name.EndsWith("." + candidate, StringComparison.Ordinal))
                {
                    layer = candidate;
                    break;
                }
            }
            var doc = XDocument.Load(file);
            var refs = doc.Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension((string?)e.Attribute("Include") ?? ""))
                .Where(n => n.Length > 0).ToArray();
            var pkgs = doc.Descendants("PackageReference")
                .Select(e => (string?)e.Attribute("Include") ?? "")
                .Where(n => n.Length > 0).ToArray();
            result.Add(new ModuleProject(file, name, layer, refs, pkgs));
        }
        return result;
    }

    /// <summary>项目所属模块前缀：无论传入 ModuleProject 还是引用名，剥离 .Layer 后缀即模块程序集名。</summary>
    private static string ModuleAssemblyOf(ModuleProject p) => StripLayerSuffix(p.Name);

    private static string StripLayerSuffix(string name)
    {
        foreach (var layer in new[] { "Domain", "Application", "Infrastructure", "Web" })
        {
            if (name.EndsWith("." + layer, StringComparison.Ordinal))
                return name[..^(layer.Length + 1)];
        }
        return name;
    }

    [Fact]
    public void DomainAssembly_MustOnlyReferenceSharedContracts()
    {
        var violations = new List<string>();
        foreach (var p in LoadModuleProjects().Where(p => p.Layer == "Domain"))
        {
            foreach (var r in p.ProjectRefs.Where(r => !FrameworkContracts.Contains(r)))
                violations.Add($"{p.Name} → {r}（Domain 只能引用平台共享契约）");
            foreach (var pkg in p.PackageRefs.Where(x => x.Contains("EntityFrameworkCore") || x.Contains("AspNetCore")))
                violations.Add($"{p.Name} → 包 {pkg}（Domain 禁止 EF Core / ASP.NET）");
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void ApplicationAssembly_MustNotReferenceInfrastructureHostOrWeb()
    {
        var violations = new List<string>();
        foreach (var p in LoadModuleProjects().Where(p => p.Layer == "Application"))
        {
            var module = ModuleAssemblyOf(p);
            foreach (var r in p.ProjectRefs)
            {
                if (!FrameworkContracts.Contains(r) && r != module + ".Domain")
                    violations.Add($"{p.Name} → {r}（Application 只能引用 Domain + 平台契约）");
            }
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void InfrastructureAssembly_MustNotReferenceHostOrWeb()
    {
        var violations = new List<string>();
        foreach (var p in LoadModuleProjects().Where(p => p.Layer == "Infrastructure"))
        {
            var module = ModuleAssemblyOf(p);
            foreach (var r in p.ProjectRefs)
            {
                if (!FrameworkContracts.Contains(r) && r != module + ".Domain" && r != module + ".Application")
                    violations.Add($"{p.Name} → {r}（Infrastructure 只能引用 Domain + Application + 平台契约）");
            }
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void HostAssembly_MustNotReferenceAnyWebAssembly()
    {
        var violations = new List<string>();
        var projects = LoadModuleProjects();
        foreach (var p in projects.Where(p => p.Layer is null))
        {
            foreach (var r in p.ProjectRefs.Where(r => r.EndsWith(".Web", StringComparison.Ordinal)))
                violations.Add($"{p.Name} → {r}（宿主禁止引用前端 RCL）");
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void WebAssembly_MustOnlyReferenceUiContracts()
    {
        var violations = new List<string>();
        foreach (var p in LoadModuleProjects().Where(p => p.Layer == "Web"))
        {
            foreach (var r in p.ProjectRefs)
            {
                if (r is not ("BlazorBoilerplate.Abstractions" or "BlazorBoilerplate.UI.Abstractions"))
                    violations.Add($"{p.Name} → {r}（前端 RCL 只能引用 UI 契约）");
            }
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_MustNotReferenceEachOtherAcrossAssemblies()
    {
        var violations = new List<string>();
        foreach (var p in LoadModuleProjects())
        {
            var owner = ModuleAssemblyOf(p);
            foreach (var r in p.ProjectRefs)
            {
                if (FrameworkContracts.Contains(r)) continue;
                var refOwner = StripLayerSuffix(r);
                if (!string.Equals(owner, refOwner, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{p.Name} → {r}（跨模块程序集引用，须改用 ChannelBus）");
            }
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_MustUseSeparateClassLibraries_NotLayerFolders()
    {
        var root = FindModulesRoot();
        var violations = new List<string>();
        foreach (var csproj in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(csproj)) continue;
            var name = Path.GetFileNameWithoutExtension(csproj);
            if (name.EndsWith(".Domain") || name.EndsWith(".Application") ||
                name.EndsWith(".Infrastructure") || name.EndsWith(".Web")) continue;
            var dir = Path.GetDirectoryName(csproj)!;
            foreach (var layer in new[] { "Domain", "Application", "Infrastructure" })
            {
                var folder = Path.Combine(dir, layer);
                if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Any())
                    violations.Add($"主项目仍含 {layer}/ 源码文件夹：{Path.GetRelativePath(root, folder)}");
            }
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void DomainEntities_MustNotHavePublicSetters()
    {
        var root = FindModulesRoot();
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file) || IsMigrationFile(file)) continue;
            var dirs = file.Split(Path.DirectorySeparatorChar);
            if (!dirs.Any(d => d.EndsWith(".Domain", StringComparison.OrdinalIgnoreCase))) continue;
            var text = File.ReadAllText(file);
            if (PublicSetterPattern().IsMatch(text))
                violations.Add(Path.GetRelativePath(root, file));
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void Controllers_MustNotContainDirectWriteOperations()
    {
        var root = FindModulesRoot();
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file)) continue;
            var text = File.ReadAllText(file);
            // 以 namespace 判定控制器，不依赖文件夹位置
            if (!Regex.IsMatch(text, @"^namespace\s+[\w.]+\.Controllers\b", RegexOptions.Multiline))
                continue;
            if (ForbiddenControllerWritePattern().IsMatch(text))
                violations.Add($"控制器含直写操作（须委托 IDispatcher）：{Path.GetRelativePath(root, file)}");
        }
        Assert.Empty(violations);
    }

    [Fact]
    public void Solution_MustNotContainRecordPocosStoreWrappersOrDuplicateCrossCuttingClasses()
    {
        var srcRoot = FindSrcRoot();
        var modulesRoot = FindModulesRoot();
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file) || IsMigrationFile(file)) continue;
            var rel = Path.GetRelativePath(srcRoot, file);
            var text = File.ReadAllText(file);
            if (ForbiddenClassPattern().IsMatch(text))
                violations.Add($"Forbidden *Record/*Store class: {rel}");
        }

        foreach (var file in Directory.EnumerateFiles(modulesRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file)) continue;
            var rel = Path.GetRelativePath(modulesRoot, file);
            var name = Path.GetFileName(file);
            if (name.Equals("RequirePermissionAttribute.cs", StringComparison.OrdinalIgnoreCase))
                violations.Add($"Duplicate RequirePermissionAttribute: {rel}");

            var text = File.ReadAllText(file);
            if (DuplicateMenuAnnouncerPattern().IsMatch(text))
                violations.Add($"Duplicate MenuAnnouncer (use BlazorBoilerplate.Abstractions.ModuleMenuAnnouncer): {rel}");
            if (HardcodedUtcTextPattern().IsMatch(text))
                violations.Add($"Hardcoded UTC timestamp in user-facing text: {rel}");
        }

        Assert.Empty(violations);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static bool IsMigrationFile(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bpublic\s+\S+\s+\w+\s*\{\s*get;\s*set;")]
    private static partial Regex PublicSetterPattern();

    /// <summary>只拦截真正的写操作，不误报只读 DbContext 接口注入与 IActionResult 的 NoContent()。</summary>
    [GeneratedRegex(@"\b(SaveChangesAsync|ExecuteDeleteAsync|ExecuteUpdateAsync|new\s+\w*DbContext\s*\(|FileStream|JsonSerializer\.Serialize|JsonSerializer\.Deserialize)\b")]
    private static partial Regex ForbiddenControllerWritePattern();

    [GeneratedRegex(@"\bclass\s+\w+(Record|Store)\b")]
    private static partial Regex ForbiddenClassPattern();

    [GeneratedRegex(@"\bclass\s+\w*MenuAnnouncer\b")]
    private static partial Regex DuplicateMenuAnnouncerPattern();

    [GeneratedRegex(@"\""[^\""]*yyyy-MM-dd[^\""]*UTC[^\""]*\""")]
    private static partial Regex HardcodedUtcTextPattern();
}
