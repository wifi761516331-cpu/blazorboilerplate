using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using BlazorBoilerplate.Abstractions.Modules;
using Platform.Localization.Application;

namespace Platform.Localization.Infrastructure;

/// <summary>
/// <see cref="IBuiltInLocalizationProvider"/> 基础设施实现：
/// 读取宿主核心内置词典及已安装模块磁盘中的 <c>localization/*.json</c> 文件。
/// </summary>
public sealed class BuiltInLocalizationProvider(IHostEnvironment hostEnv, IConfiguration configuration) : IBuiltInLocalizationProvider
{
    private static readonly IReadOnlyList<BuiltInResourceSeed> CachedCoreEntries =
        BuiltInLocalizationResources.Entries
            .Select(e => new BuiltInResourceSeed(e.ModuleId, e.Key, e.ZhCn, e.EnUs))
            .ToArray();

    public IReadOnlyList<BuiltInResourceSeed> CoreEntries => CachedCoreEntries;

    public string GetValueForSeed(BuiltInResourceSeed seed, string culture) =>
        culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? seed.ZhCn : seed.EnUs;

    public string? TryGetDefaultValue(string culture, string key) =>
        BuiltInLocalizationResources.TryGetDefaultValue(culture, key)
        ?? TryGetModuleJsonDefault(culture, key);

    public async Task<IReadOnlyList<(string ModuleId, string Culture, Dictionary<string, string> Entries)>> ReadModuleBundlesAsync(
        CancellationToken ct = default)
    {
        var result = new List<(string ModuleId, string Culture, Dictionary<string, string> Entries)>();
        var modulesRoot = GetModulesRoot();
        if (!Directory.Exists(modulesRoot))
            return result;

        foreach (var moduleDir in Directory.EnumerateDirectories(modulesRoot))
        {
            var moduleId = Path.GetFileName(moduleDir);
            foreach (var versionDir in Directory.EnumerateDirectories(moduleDir))
            {
                var locDir = Path.Combine(versionDir, "localization");
                if (!Directory.Exists(locDir)) continue;

                foreach (var jsonFile in Directory.EnumerateFiles(locDir, "*.json"))
                {
                    var culture = Path.GetFileNameWithoutExtension(jsonFile);
                    try
                    {
                        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(
                            await File.ReadAllTextAsync(jsonFile, Encoding.UTF8, ct));
                        if (entries is { Count: > 0 })
                            result.Add((moduleId, culture, entries));
                    }
                    catch { /* 忽略损坏的模块词典文件 */ }
                }
            }
        }

        return result;
    }

    private string GetModulesRoot() =>
        ModulePathResolver.Resolve(
            configuration["ModuleRuntime:PackagesRoot"],
            hostEnv.ContentRootPath,
            Directory.GetCurrentDirectory());

    private string? TryGetModuleJsonDefault(string culture, string key)
    {
        var modulesRoot = GetModulesRoot();
        if (!Directory.Exists(modulesRoot)) return null;
        foreach (var jsonFile in Directory.EnumerateFiles(modulesRoot, $"{culture}.json", SearchOption.AllDirectories))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(jsonFile, Encoding.UTF8));
                if (dict is not null)
                {
                    foreach (var kv in dict)
                    {
                        if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                            return kv.Value;
                    }
                }
            }
            catch { }
        }
        return null;
    }
}
