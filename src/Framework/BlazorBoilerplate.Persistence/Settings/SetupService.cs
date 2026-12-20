using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Persistence;

/// <summary>首装状态（持久化于 data/setup.json，不入数据库）。</summary>
public sealed class SetupState
{
    public bool Installed { get; set; }

    /// <summary>数据库 Provider（DbProviders 常量之一）。</summary>
    public string Provider { get; set; } = DbProviders.Sqlite;

    /// <summary>连接串（SQLite 可为空）。</summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>初始管理员邮箱。</summary>
    public string AdminEmail { get; set; } = "";

    /// <summary>初始管理员密码（仅作首装传递：经 Platform.AdminPassword 交给身份模块种子，种子后即删除）。</summary>
    public string AdminPassword { get; set; } = "";

    public DateTimeOffset CompletedAt { get; set; }
}

/// <summary>首装服务：状态读取、完成安装（EF Core 迁移建库 + 种子默认设置）。</summary>
public sealed class SetupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _stateFile;
    private readonly string _dataDirectory;
    private readonly ILogger<SetupService> _logger;
    private volatile SetupState? _cachedState;

    /// <param name="configuration">平台配置（数据目录来自 BlazorBoilerplate:DataDirectory）。</param>
    /// <param name="logger">日志。</param>
    /// <param name="contentRootPath">宿主内容根目录：未配置数据目录时回退到 {contentRootPath}/data。</param>
    public SetupService(IConfiguration configuration, ILogger<SetupService> logger, string? contentRootPath = null)
    {
        _dataDirectory = PlatformDataDirectory.Resolve(configuration, contentRootPath ?? Directory.GetCurrentDirectory());
        Directory.CreateDirectory(_dataDirectory);
        _stateFile = Path.Combine(_dataDirectory, "setup.json");
        _logger = logger;
    }

    public string DataDirectory => _dataDirectory;

    /// <summary>当前首装状态（文件缺失 = 未安装；安装完成后缓存在内存，避免每次 HTTP 请求同步读盘）。</summary>
    public SetupState GetState()
    {
        var cached = _cachedState;
        if (cached is { Installed: true })
            return cached;

        try
        {
            if (!File.Exists(_stateFile))
                return new SetupState();
            var state = JsonSerializer.Deserialize<SetupState>(File.ReadAllText(_stateFile), JsonOptions)
                        ?? new SetupState();
            if (state.Installed)
                _cachedState = state;
            return state;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "setup.json 读取失败，按未安装处理");
            return new SetupState();
        }
    }

    /// <summary>清除内存态安装状态缓存（测试或重置安装状态时调用）。</summary>
    public void InvalidateCache() => _cachedState = null;

    public bool IsInstalled => GetState().Installed;

    /// <summary>完成安装：EF Core 迁移建库 → 种子默认设置 → 持久化 setup.json（幂等）。</summary>
    public async Task<SetupState> CompleteAsync(SetupState newState, CancellationToken ct = default)
    {
        if (!DbProviders.IsValid(newState.Provider))
            throw new InvalidOperationException($"不支持的数据库 Provider：{newState.Provider}");

        // 1. 建库（统一入口：SQLite 走 Migrations，PostgreSQL/MySQL/SqlServer 走原生幂等建表）
        await using (var db = new PlatformDbContext(
            DbOptionsFactory.Create(newState.Provider, newState.ConnectionString, _dataDirectory)))
        {
            await db.Database.EnsureSchemaAsync(ct);

            // 2. 种子/覆盖：管理员邮箱、一次性初始密码与安装标记
            var adminEmail = (newState.AdminEmail ?? "").Trim().ToLowerInvariant();
            newState.AdminEmail = adminEmail;

            await UpsertSettingAsync(db, "Platform.InstalledAt", DateTimeOffset.UtcNow.ToString("O"), ct);
            await UpsertSettingAsync(db, "Platform.AdminEmail", adminEmail, ct);
            await UpsertSettingAsync(db, "Platform.DbProvider", newState.Provider, ct);
            if (!string.IsNullOrWhiteSpace(newState.AdminPassword))
                await UpsertSettingAsync(db, "Platform.AdminPassword", newState.AdminPassword, ct);
            await db.SaveChangesAsync(ct);
        }

        // 3. 持久化 setup.json（清空明文管理员密码，绝不落盘留存）
        newState.AdminPassword = "";
        newState.Installed = true;
        newState.CompletedAt = DateTimeOffset.UtcNow;
        await File.WriteAllTextAsync(_stateFile, JsonSerializer.Serialize(newState, JsonOptions), ct);
        _cachedState = newState;
        _logger.LogInformation("安装完成：Provider={Provider}", newState.Provider);
        return newState;
    }

    private static async Task UpsertSettingAsync(PlatformDbContext db, string key, string value, CancellationToken ct)
    {
        var existing = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (existing is null)
            db.Settings.Add(new PlatformSetting { Key = key, Value = value });
        else
            existing.Value = value;
    }
}
