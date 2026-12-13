using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>V2.0 §11.6：核心项目不得绑定具体 ORM / 缓存 / 认证 / 业务实现。</summary>
public class CqrsDependencyBoundaryTests
{
    private static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Framework", "BlazorBoilerplate.Core"));

    private static readonly string[] ForbiddenTokens =
    [
        "EntityFrameworkCore", "Dapper", "Redis", "SqlClient", "MongoDB",
        "AspNetCore.Authorization", "TenantId", "TenantContext", "Microsoft.Extensions.Caching"
    ];

    [Fact]
    public void CoreProject_OnlyDependsOnDiAndLoggingAbstractions()
    {
        var csproj = File.ReadAllText(Path.Combine(ProjectRoot, "BlazorBoilerplate.Core.csproj"));

        Assert.Contains("Microsoft.Extensions.DependencyInjection.Abstractions", csproj);
        Assert.Contains("Microsoft.Extensions.Logging.Abstractions", csproj);
        Assert.DoesNotContain("ProjectReference", csproj);
        Assert.All(ForbiddenTokens, token => Assert.DoesNotContain(token, csproj, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CoreSources_DoNotReferenceConcreteInfrastructure()
    {
        var sourceFiles = Directory.GetFiles(ProjectRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var content = File.ReadAllText(file);
            Assert.All(ForbiddenTokens, token =>
                Assert.DoesNotContain(token, content, StringComparison.OrdinalIgnoreCase));
        }
    }
}
