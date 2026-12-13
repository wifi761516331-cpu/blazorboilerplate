using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Localization.Web.Routes;

public sealed class LocalizationRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/localization", "Localization.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
    }
}

