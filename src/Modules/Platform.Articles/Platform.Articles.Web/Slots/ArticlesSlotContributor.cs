using System;
using BlazorBoilerplate.Abstractions;
using Platform.Articles.Web.Components;

namespace Platform.Articles.Web.Slots;

/// <summary>把资讯列表作为插件挂到个人中心「文章」Tab。</summary>
public sealed class ArticlesSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.AccountCenterTabs, typeof(ArticleNewsTab), new UiSlotOptions
        {
            Key = "articles.account-center.tab",
            DisplayName = "科技资讯",
            Description = "每日聚合国内外科技新闻",
            Order = 10
        });
}
