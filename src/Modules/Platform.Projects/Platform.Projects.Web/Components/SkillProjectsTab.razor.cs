using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using BlazorBoilerplate.Abstractions;

namespace Platform.Projects.Web.Components;

/// <summary>个人中心「项目」Tab：SkillHub 高分技能（图文卡片，后台下载技能包到项目库，支持换一批与重复取包）。</summary>
public partial class SkillProjectsTab : IAccountCenterTab
{
    public string TabTitle => "项目";

    [Inject] private IJSRuntime Js { get; set; } = default!;

    private sealed class SkillVm
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Url { get; set; } = "";
        public string IconUrl { get; set; } = "";
        public string Slug { get; set; } = "";
        public string Handle { get; set; } = "";
        public string Category { get; set; } = "";
        public string Publisher { get; set; } = "";
        public long Score { get; set; }
        public long Downloads { get; set; }
        public long Stars { get; set; }
    }

    private List<SkillVm> _skills = [];
    private long _total;
    private HashSet<string> _downloaded = [];
    private HashSet<string> _saving = [];
    private bool _loading = true;
    private int _page = 1;
    private const int PageSize = 30;
    private static readonly Random Rng = new();

    /// <summary>数量企业化格式：7841252 → 784.1 万。</summary>
    private static string FormatCount(long count) =>
        count >= 10000 ? $"{count / 10000.0:0.#} 万" : count.ToString("N0");

    protected override async Task OnInitializedAsync()
    {
        // 首次加载随机起始页：避免每次进页面都是同一批高分技能
        _page = Rng.Next(1, 6);
        await LoadAsync();

        // 随机页拉不到数据（如榜单不足该页数）时回退第 1 页兜底
        if (!_loading && _skills.Count == 0 && _page != 1)
        {
            _page = 1;
            await LoadAsync(true);
        }
    }

    /// <summary>拉取榜单分页（refresh=true 绕过服务端 30 分钟缓存）。</summary>
    private async Task LoadAsync(bool refresh = false)
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var result = await http.GetDataAsync<PagedVm>(
                $"api/projects/skills?take={PageSize}&page={_page}{(refresh ? "&refresh=true" : "")}");
            if (result is not null)
            {
                _skills = result.Items ?? [];
                _total = result.Total;
            }
            else
            {
                _skills = [];
            }
            _downloaded = (await http.GetDataAsync<List<string>>("api/projects/skills/downloaded") ?? [])
                .ToHashSet(StringComparer.Ordinal);
        }
        catch
        {
            _skills = [];
        }
        finally
        {
            _loading = false;
        }
    }

    private sealed class PagedVm
    {
        public List<SkillVm> Items { get; set; } = [];
        public long Total { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
    }

    /// <summary>总页数（服务端 total 封顶 3000 / 每页 30，即最多 100 页）。</summary>
    private int TotalPages => (int)Math.Min(100, Math.Max(1, (_total + PageSize - 1) / PageSize));

    /// <summary>可见页码序列：1 … (当前页±2) … 末页，省略处用 0 占位。</summary>
    private IEnumerable<int> VisiblePages
    {
        get
        {
            var last = TotalPages;
            yield return 1;
            var from = Math.Max(2, _page - 2);
            var to = Math.Min(last - 1, _page + 2);
            if (from > 2) yield return 0;
            for (var p = from; p <= to; p++) yield return p;
            if (to < last - 1) yield return 0;
            if (last > 1) yield return last;
        }
    }

    /// <summary>翻页；翻到空页（缓存/榜单不足）时回退第 1 页。</summary>
    private async Task GoToAsync(int page)
    {
        if (_loading || page == _page || page < 1 || page > TotalPages)
            return;
        _page = page;
        await LoadAsync();
        if (_skills.Count == 0 && _page > 1)
        {
            _page = 1;
            await LoadAsync();
        }
    }

    private async Task DownloadAsync(SkillVm skill)
    {
        if (_downloaded.Contains(skill.Slug) || !_saving.Add(skill.Slug))
            return;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var slug = Uri.EscapeDataString(skill.Slug);
            var handle = string.IsNullOrWhiteSpace(skill.Handle)
                ? ""
                : $"?handle={Uri.EscapeDataString(skill.Handle)}";

            // 第 1 步：后台完成下载（服务端拉取 zip 落盘 + 元数据入库）
            var result = await http.PostApiAsync($"api/projects/skills/{slug}/download{handle}");
            if (!result.Success)
                return;
            _downloaded.Add(skill.Slug);

            await SavePackageAsync(skill, slug);
        }
        catch
        {
            // 下载失败保持未下载状态，用户可重试
        }
        finally
        {
            _saving.Remove(skill.Slug);
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>已下载过的技能再次获取：直接从服务端项目库取包另存（不重复拉外网）。</summary>
    private async Task SaveAgainAsync(SkillVm skill)
    {
        if (!_saving.Add(skill.Slug))
            return;
        try
        {
            await SavePackageAsync(skill, Uri.EscapeDataString(skill.Slug));
        }
        catch
        {
            // 忽略：用户可重试
        }
        finally
        {
            _saving.Remove(skill.Slug);
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>通过后台接口取 zip 文件流，触发浏览器另存（前端不直连外网）。</summary>
    private async Task SavePackageAsync(SkillVm skill, string encodedSlug)
    {
        var http = HttpClientFactory.CreateClient("api");
        var response = await http.GetAsync($"api/projects/skills/{encodedSlug}/package");
        if (!response.IsSuccessStatusCode)
            return;
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var dataUrl = $"data:application/zip;base64,{Convert.ToBase64String(bytes)}";
        await Js.InvokeVoidAsync("eval",
            $"var a=document.createElement('a');a.href='{dataUrl}';a.download='{skill.Slug}.zip';" +
            "document.body.appendChild(a);a.click();a.remove();");
    }
}
