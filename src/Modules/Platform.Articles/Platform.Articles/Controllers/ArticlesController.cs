using Microsoft.AspNetCore.Mvc;
using Platform.Articles.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Articles.Controllers;

/// <summary>科技资讯 API：个人中心文章插件的数据源。</summary>
[RequirePermission("articles.Read")]
public sealed class ArticlesController(IDispatcher dispatcher) : PlatformControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResult<IReadOnlyList<TechNewsDto>>>> News(
        [FromQuery] int take = 20, CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<ListTechNewsQuery, IReadOnlyList<TechNewsDto>>(new(take), ct));

    [HttpPost]
    [RequirePermission("articles.Refresh")]
    public async Task<ActionResult<ApiResult<int>>> Refresh(CancellationToken ct) =>
        Success(await dispatcher.SendAsync<RefreshTechNewsCommand, int>(new(), ct));
}
