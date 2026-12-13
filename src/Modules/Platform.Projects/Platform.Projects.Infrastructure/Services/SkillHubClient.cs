using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Platform.Projects.Application;

namespace Platform.Projects.Infrastructure;

/// <summary>
/// SkillHub 公开 API 客户端：https://api.skillhub.cn/api/skills?sortBy=score
/// 内存缓存 30 分钟，避免每次打开个人中心都打外部接口。
/// </summary>
public sealed class SkillHubClient(HttpClient http, IMemoryCache cache, ILogger<SkillHubClient> logger)
    : ISkillHubClient
{
    private const string CacheKey = "projects.skillhub.top";
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public async Task<PagedSkillListDto> GetTopSkillsAsync(int take, int page = 1, bool refresh = false, CancellationToken ct = default)
    {
        var cacheKey = $"{CacheKey}:p{page}";
        if (!refresh && cache.TryGetValue(cacheKey, out List<SkillItemDto>? cached) && cached is { Count: > 0 })
            return new PagedSkillListDto(cached.Take(take).ToList(), CacheTotals.GetOrAdd(page, cached.Count), page, take);

        try
        {
            using var response = await http.GetAsync(
                $"https://api.skillhub.cn/api/skills?page={page}&pageSize=30&sortBy=score", ct);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadFromJsonAsync<SkillHubResponse>(JsonOptions, ct);
            var items = (payload?.Data?.Skills ?? [])
                .Select(Map)
                .Where(x => x is not null)
                .Cast<SkillItemDto>()
                .ToList();
            cache.Set(cacheKey, items, Ttl);
            // SkillHub 榜单 26 万+条，深尾页对个人中心无意义：仅暴露前 100 页（3000 条）供分页
            var total = Math.Min(payload?.Data?.Total ?? items.Count, 100 * 30);
            CacheTotals[page] = total;
            return new PagedSkillListDto(items.Take(take).ToList(), total, page, take);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(ex, "SkillHub 技能获取失败");
            return new PagedSkillListDto([], 0, page, take);
        }
    }

    /// <summary>缓存命中时补记各页 total（缓存只存条目不存总数，这里按页记录最近值）。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, long> CacheTotals = new();

    /// <summary>SkillHub 官方技能包下载接口（api/v1/download?slug=…&namespace=发布者，返回 zip）。
    /// 官网前端 getSkillDownloadUrl 即此格式；slug 不唯一，namespace（发布者 handle）用于消歧。</summary>
    private const string DownloadUrlFormat = "https://api.skillhub.cn/api/v1/download?slug={0}";

    public async Task<byte[]?> DownloadPackageAsync(string slug, string? handle = null, CancellationToken ct = default)
    {
        var url = string.Format(DownloadUrlFormat, Uri.EscapeDataString(slug));
        if (!string.IsNullOrWhiteSpace(handle))
            url += "&namespace=" + Uri.EscapeDataString(handle);
        try
        {
            using var response = await http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            // 校验 zip 魔数，避免把错误页/HTML 存成包
            return bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K' ? bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "SkillHub 技能包下载失败：{Slug}", slug);
            return null;
        }
    }

    private static SkillItemDto? Map(SkillHubSkill skill)
    {
        if (string.IsNullOrWhiteSpace(skill.Slug))
            return null;

        var description = FirstNonEmpty(skill.DescriptionZh, skill.Description);
        return new SkillItemDto
        {
            Slug = skill.Slug,
            Handle = skill.Namespace?.Handle ?? "",
            Name = FirstNonEmpty(skill.Name, skill.Slug),
            Description = Truncate(description, 160),
            Url = NormalizeHomepage(skill.Homepage),
            IconUrl = skill.IconUrl ?? "",
            Category = skill.Category ?? "",
            Publisher = skill.Publisher?.Name is { Length: > 0 } pub ? pub : "社区",
            Score = (long)Math.Round(skill.Score ?? 0),
            Downloads = (long)(skill.Downloads ?? 0),
            Installs = (long)(skill.Installs ?? 0),
            Stars = (long)(skill.Stars ?? 0),
            UpdatedAtUtc = skill.UpdatedAtMs is > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)skill.UpdatedAtMs.Value)
                : DateTime.UtcNow
        };
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    /// <summary>
    /// homepage 返回的是 https://api.skillhub.cn/{handle}/{slug}（API 域名，浏览器直接访问 405）。
    /// 官网技能详情页路由为 /skills/{handle}/{slug}（SPA bundle 内路由正则 ^/skills/([^/]+)$ 重写而来），
    /// 换算成 https://skillhub.cn/skills/{handle}/{slug}。
    /// </summary>
    private static string NormalizeHomepage(string? homepage)
    {
        const string apiHost = "https://api.skillhub.cn/";
        if (string.IsNullOrWhiteSpace(homepage))
            return "";
        return homepage.StartsWith(apiHost, StringComparison.OrdinalIgnoreCase)
            ? "https://skillhub.cn/skills/" + homepage[apiHost.Length..]
            : homepage;
    }

    private static string Truncate(string text, int max) =>
        string.IsNullOrEmpty(text) || text.Length <= max ? text : text[..max] + "…";
}

// ── SkillHub 响应契约（仅本客户端使用，与外部 JSON 结构一一对应）──────────────

/// <summary>https://api.skillhub.cn/api/skills 响应根。</summary>
internal sealed class SkillHubResponse
{
    [JsonPropertyName("data")]
    public SkillHubData? Data { get; set; }
}

internal sealed class SkillHubData
{
    [JsonPropertyName("skills")]
    public List<SkillHubSkill> Skills { get; set; } = [];

    /// <summary>榜单总条数（SkillHub 全量 26 万+，供分页器使用）。</summary>
    [JsonPropertyName("total")]
    public long? Total { get; set; }
}

/// <summary>单个技能条目：字段名与 SkillHub API 返回保持原样。</summary>
internal sealed class SkillHubSkill
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("slug")]
    public string? Slug { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("description_zh")]
    public string? DescriptionZh { get; set; }

    [JsonPropertyName("homepage")]
    public string? Homepage { get; set; }

    [JsonPropertyName("iconUrl")]
    public string? IconUrl { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; }

    [JsonPropertyName("publisher")]
    public SkillHubPublisher? Publisher { get; set; }

    /// <summary>命名空间（发布者 handle + 公开 slug）；slug 不唯一，handle 用于详情页路由与下载消歧。</summary>
    [JsonPropertyName("namespace")]
    public SkillHubNamespace? Namespace { get; set; }

    /// <summary>评分（API 可能返回小数，用 double 承接）。</summary>
    [JsonPropertyName("score")]
    public double? Score { get; set; }

    [JsonPropertyName("downloads")]
    public double? Downloads { get; set; }

    [JsonPropertyName("installs")]
    public double? Installs { get; set; }

    [JsonPropertyName("stars")]
    public double? Stars { get; set; }

    /// <summary>Unix 毫秒时间戳。</summary>
    [JsonPropertyName("updated_at")]
    public long? UpdatedAtMs { get; set; }
}

internal sealed class SkillHubPublisher
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

internal sealed class SkillHubNamespace
{
    [JsonPropertyName("handle")]
    public string? Handle { get; set; }

    [JsonPropertyName("publicSlug")]
    public string? PublicSlug { get; set; }
}
