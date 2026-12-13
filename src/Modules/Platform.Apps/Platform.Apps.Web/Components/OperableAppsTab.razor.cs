using Microsoft.AspNetCore.Components;
using BlazorBoilerplate.Abstractions;

namespace Platform.Apps.Web.Components;

/// <summary>个人中心「应用」Tab：按权限展示可操作的已加载模块卡片。</summary>
public partial class OperableAppsTab : IAccountCenterTab
{
    public string TabTitle => "应用";
    private sealed class OperableAppVm
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Icon { get; set; } = "appstore";
        public string Path { get; set; } = "#";
        public int PermissionCount { get; set; }
    }

    private List<OperableAppVm> _apps = [];
    private bool _loading = true;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _apps = await http.GetDataAsync<List<OperableAppVm>>("api/apps/operable") ?? [];
        }
        catch
        {
            _apps = [];
        }
        finally
        {
            _loading = false;
        }
    }
}
