using AntDesign.ProLayout;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

var baseAddress = new Uri(builder.HostEnvironment.BaseAddress);

// Ant Design Blazor + ProLayout 默认配置（与服务端保持一致）
builder.Services.AddAntDesign();
builder.Services.Configure<ProSettings>(o =>
{
    o.NavTheme = "dark";
    o.Layout = "side";
    o.ContentWidth = "Fluid";
    o.FixedHeader = false;
    o.FixSiderbar = true;
    o.Title = "轻搭平台";
    o.PrimaryColor = "daybreak";
    o.HeaderRender = true;
    o.FooterRender = true;
    o.MenuRender = true;
    o.MenuHeaderRender = true;
    o.HeaderHeight = 48;
});

// WASM 端认证态：通过同源 /api/webauth/me 从 BFF HttpOnly Cookie 还原 ClaimsPrincipal
builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = baseAddress });
builder.Services.AddScoped<ClientAuthenticationStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<ClientAuthenticationStateProvider>());

// WASM 端 API 客户端：全部走同源 BFF 代理（Host.Web 自动注入 Bearer Token 转发至 Host.Api）
builder.Services.AddHttpClient("api", c =>
{
    c.BaseAddress = baseAddress;
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient<ModulesApiClient>(c =>
{
    c.BaseAddress = baseAddress;
    c.Timeout = TimeSpan.FromSeconds(60);
});
builder.Services.AddHttpClient<SetupApiClient>(c =>
{
    c.BaseAddress = baseAddress;
    c.Timeout = TimeSpan.FromSeconds(60);
});

// WASM 端动态模块前端目录：预加载共享契约 + 全部已激活模块的 *.Web.dll
using var bootstrapHttp = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(30) };
var moduleCatalog = new ClientModuleCatalog(bootstrapHttp);
await moduleCatalog.PreloadAsync();
builder.Services.AddSingleton(moduleCatalog);
builder.Services.AddSingleton<IModuleFrontendControl>(moduleCatalog);
builder.Services.AddScoped<ClientLocalizationService>();
builder.Services.AddScoped<BlazorBoilerplate.Abstractions.ILocalizationService>(sp =>
    sp.GetRequiredService<ClientLocalizationService>());
builder.Services.AddScoped<BlazorBoilerplate.Abstractions.ISiteSettingsService, ClientSiteSettingsService>();
builder.Services.AddScoped<BlazorBoilerplate.Abstractions.ISlotWidgetStateService, ClientSlotWidgetStateService>();
builder.Services.AddScoped<UserThemePreferenceService>();
builder.Services.AddScoped<AccountStateService>();

await builder.Build().RunAsync();

