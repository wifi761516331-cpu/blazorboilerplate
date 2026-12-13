using Microsoft.AspNetCore.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Articles.Web.Components;

/// <summary>个人中心「文章」Tab：每日国内外科技新闻（图文卡片）。</summary>
public partial class ArticleNewsTab : IAccountCenterTab
{
    public string TabTitle => "文章";

    private sealed class TechNewsVm
    {
        public string Title { get; set; } = "";
        public string Summary { get; set; } = "";
        public string Url { get; set; } = "";
        public string Source { get; set; } = "";
        public string Region { get; set; } = "";
        public DateTime PublishedAtUtc { get; set; }
    }

    private List<TechNewsVm> _items = [];
    private bool _loading;

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _items = await http.GetDataAsync<List<TechNewsVm>>("api/articles/news?take=20") ?? [];
        }
        catch
        {
            _items = [];
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            await http.PostApiAsync("api/articles/news/refresh");
            await LoadAsync();
        }
        catch
        {
            _loading = false;
        }
    }

    private static string GetRegionClass(string region) =>
        region == "国内" ? "region-domestic" : "region-international";

    private static string GetRegionGlyph(string region) =>
        region == "国内" ? "中" : "际";

    /// <summary>企业应用常用的相对时间文案（刚刚 / n 分钟前 / n 小时前 / 超过一周回退日期）。</summary>
    private static string RelativeTime(DateTime utc)
    {
        if (utc == default)
            return "";
        var local = utc.ToLocalTime();
        var diff = DateTime.Now - local;
        if (diff.TotalMinutes < 1) return "刚刚";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes} 分钟前";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours} 小时前";
        if (diff.TotalDays < 7) return $"{(int)diff.TotalDays} 天前";
        return local.ToString("MM-dd HH:mm");
    }
}
