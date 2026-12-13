using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Articles.Application;
using Platform.Articles.Domain;
using BlazorBoilerplate.Persistence;

namespace Platform.Articles.Infrastructure;

/// <summary>
/// 科技新闻抓取器：国内 IT之家 + 国际 TechCrunch RSS，每日缓存到 articles.db。
/// 任一源失败时保留另一源数据，不阻断页面。
/// </summary>
public sealed class TechNewsFetcher(
    Func<ArticleDbContext> dbFactory,
    ILogger<TechNewsFetcher> logger) : ITechNewsFetcher
{
    private static readonly (string Url, string Region, string Source)[] Feeds =
    [
        ("https://www.ithome.com/rss/", "国内", "IT之家"),
        ("https://techcrunch.com/feed/", "国际", "TechCrunch")
    ];

    public async Task<int> RefreshAsync(CancellationToken ct = default)
    {
        var items = new List<TechNewsItem>();
        // 部分源（如 TechCrunch）拒绝无 UA 的默认请求，伪装常规浏览器头
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36");
        foreach (var feed in Feeds)
        {
            try
            {
                var xml = await client.GetStringAsync(feed.Url, ct);
                items.AddRange(ParseFeed(xml, feed.Region, feed.Source));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
            {
                logger.LogWarning(ex, "科技资讯抓取失败：{Source}", feed.Source);
            }
        }

        if (items.Count == 0)
            return 0;

        await using var db = dbFactory();
        await db.Database.EnsureCreatedAsync(ct);
        var old = await db.News.ToListAsync(ct);
        db.News.RemoveRange(old);
        db.News.AddRange(items.OrderByDescending(x => x.PublishedAtUtc).Take(40));
        return await db.SaveChangesAsync(ct);
    }

    private static IEnumerable<TechNewsItem> ParseFeed(string xml, string region, string source)
    {
        var doc = XDocument.Parse(xml);
        return doc.Descendants("item")
            .Take(20)
            .Select(item =>
            {
                var title = item.Element("title")?.Value ?? "";
                var link = item.Element("link")?.Value ?? "";
                var rawSummary = item.Element("description")?.Value ?? "";
                var summary = Regex.Replace(WebUtility.HtmlDecode(rawSummary), "<[^>]+>", " ");
                summary = Regex.Replace(summary, "\\s+", " ").Trim();
                var published = DateTime.UtcNow;
                var pubDate = item.Element("pubDate")?.Value;
                if (!string.IsNullOrWhiteSpace(pubDate) &&
                    DateTimeOffset.TryParse(pubDate, out var parsed))
                    published = parsed.UtcDateTime;
                var category = item.Element("category")?.Value ?? "科技";
                return TechNewsItem.Create(title, summary, link, source, region, category, published);
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.Url));
    }
}
