using Microsoft.EntityFrameworkCore;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// EF Core 设计时多 Provider 辅助：支持通过环境变量 <c>EF_PROVIDER</c>（sqlite / postgresql / mysql）
/// 按数据库分别生成独立迁移文件，例如：
/// <code>
///   EF_PROVIDER=postgresql dotnet ef migrations add InitialPostgreSql --output-dir Migrations/PostgreSql
///   EF_PROVIDER=mysql      dotnet ef migrations add InitialMySql      --output-dir Migrations/MySql
/// </code>
/// </summary>
public static class DesignTimeProviderHelper
{
    public static DbContextOptions<TContext> CreateOptions<TContext>(string[] args, string defaultSqliteFile)
        where TContext : DbContext
    {
        var provider = ResolveProvider(args);
        var conn = provider switch
        {
            DbProviders.PostgreSql => Environment.GetEnvironmentVariable("EF_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=design;Username=postgres;Password=123456",
            DbProviders.MySql => Environment.GetEnvironmentVariable("EF_CONNECTION")
                ?? "Server=localhost;Port=3306;Database=design;Uid=root;Pwd=123456",
            DbProviders.SqlServer => Environment.GetEnvironmentVariable("EF_CONNECTION")
                ?? "Server=localhost;Database=design;Trusted_Connection=True;TrustServerCertificate=True",
            _ => ""
        };

        return DbOptionsFactory.Create<TContext>(provider, conn, dataDirectory: ".", sqliteFileName: defaultSqliteFile);
    }

    private static string ResolveProvider(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--provider", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1].Trim().ToLowerInvariant();
        }
        var env = Environment.GetEnvironmentVariable("EF_PROVIDER");
        return string.IsNullOrWhiteSpace(env) ? DbProviders.Sqlite : env.Trim().ToLowerInvariant();
    }
}
