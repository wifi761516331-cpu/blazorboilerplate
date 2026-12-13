using Platform.Projects.Web.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Projects.Web.Slots;

/// <summary>把 SkillHub 技能卡片挂到个人中心「项目」Tab。</summary>
public sealed class ProjectsSlotContributor : IUiSlotContributor
{
    public void Contribute(IUiSlotCollection slots) =>
        slots.Add(KnownSlots.AccountCenterTabs, typeof(SkillProjectsTab), new UiSlotOptions
        {
            Key = "projects.account-center.tab",
            DisplayName = "技能项目",
            Description = "SkillHub 高分技能",
            Order = 10
        });
}
