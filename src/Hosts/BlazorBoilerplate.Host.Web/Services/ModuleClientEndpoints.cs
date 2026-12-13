using System.Reflection;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// WASM 端动态模块前端分发端点（参考 blazorboilerplate ModuleClientEndpoints）：
/// 1) GET  /_modules/client/manifest.json              — 下发共享契约 + 当前已加载模块前端清单与页面权限；
/// 2) GET  /_modules/client/shared/{fileName}          — 下发 BlazorBoilerplate.Abstractions.dll；
/// 3) GET  /_modules/client/{id}/{version}/{fileName}  — 下发模块 *.Web.dll；
/// 4) POST /_modules/client/{id}/load | unload         — 供 WASM 端模块装卸时同步刷新服务端注册表。
/// </summary>
public static class ModuleClientEndpoints
{
    private static readonly string[] SharedClientAssemblies = ["BlazorBoilerplate.Abstractions.dll"];

    public static IEndpointRouteBuilder MapModuleClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/_modules/client");

        group.MapGet("/manifest.json", (ModuleFrontendLoader loader, ModuleFrontendRegistry registry) =>
        {
            var modules = new List<ClientModuleDescriptor>();
            if (Directory.Exists(loader.ModulesRoot))
            {
                foreach (var manifestPath in Directory.EnumerateFiles(loader.ModulesRoot, "manifest.json", SearchOption.AllDirectories))
                {
                    try
                    {
                        var manifest = System.Text.Json.JsonSerializer.Deserialize<ModuleManifest>(
                            File.ReadAllText(manifestPath));
                        if (manifest is null || string.IsNullOrWhiteSpace(manifest.FrontendAssembly))
                            continue;

                        // 仅下发当前处于加载态的模块前端（卸载后从清单移除）
                        var loadedAsm = registry.FindByModule(manifest.Id);
                        if (loadedAsm is null)
                            continue;

                        var dllFileName = manifest.FrontendAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                            ? manifest.FrontendAssembly
                            : manifest.FrontendAssembly + ".dll";

                        var pagePerms = ReadPagePermissions(loadedAsm);
                        var slots = ReadSlots(loadedAsm, manifest.Id);
                        var dllPath = Path.Combine(Path.GetDirectoryName(manifestPath)!, dllFileName);
                        var fileHash = File.Exists(dllPath) ? File.GetLastWriteTimeUtc(dllPath).Ticks.ToString("x") : manifest.Version;
                        modules.Add(new ClientModuleDescriptor(manifest.Id, manifest.Version, dllFileName, pagePerms, slots, fileHash));
                    }
                    catch { /* 跳过无效 manifest */ }
                }
            }

            return Results.Ok(new ClientModuleManifest(
                $"v{registry.Version}",
                SharedClientAssemblies,
                [.. modules]));
        }).AllowAnonymous();

        group.MapGet("/shared/{fileName}", (string fileName, HttpContext ctx) =>
        {
            if (!SharedClientAssemblies.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                return Results.NotFound();

            var fullPath = Path.Combine(AppContext.BaseDirectory, fileName);
            if (!File.Exists(fullPath))
                return Results.NotFound();

            ctx.Response.Headers.CacheControl = "public, max-age=3600";
            return Results.File(fullPath, "application/octet-stream");
        }).AllowAnonymous();

        group.MapGet("/{moduleId}/{version}/{fileName}", (
            string moduleId, string version, string fileName, ModuleFrontendLoader loader, HttpContext ctx) =>
        {
            if (moduleId.Contains("..") || version.Contains("..") || fileName.Contains("..") ||
                !fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest();

            var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(loader.ModulesRoot)) + Path.DirectorySeparatorChar;
            var filePath = Path.GetFullPath(Path.Combine(loader.ModulesRoot, moduleId, version, fileName));
            if (!filePath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
                return Results.NotFound();

            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.File(filePath, "application/octet-stream");
        }).AllowAnonymous();

        group.MapPost("/{moduleId}/load", (HttpContext ctx, string moduleId, ModuleFrontendLoader loader) =>
        {
            if (!ctx.User.HasPermission("Modules.Manage"))
                return Results.Forbid();
            var ok = loader.LoadOne(moduleId);
            return Results.Ok(new { ok, moduleId });
        }).RequireAuthorization().DisableAntiforgery();

        group.MapPost("/{moduleId}/unload", (HttpContext ctx, string moduleId, ModuleFrontendLoader loader) =>
        {
            if (!ctx.User.HasPermission("Modules.Manage"))
                return Results.Forbid();
            var ok = loader.UnloadOne(moduleId);
            return Results.Ok(new { ok, moduleId });
        }).RequireAuthorization().DisableAntiforgery();

        MapModuleAssets(endpoints);

        return endpoints;
    }

    /// <summary>模块自治静态资源（样式 / 图片 / 国旗等）：/_modules/assets/{moduleId}/{**path} → modules/installed/{id}/{ver}/assets/{path}。</summary>
    private static void MapModuleAssets(IEndpointRouteBuilder endpoints)
    {
        var contentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();

        endpoints.MapGet("/_modules/assets/{moduleId}/{**path}", (
            string moduleId, string path, ModuleFrontendLoader loader, HttpContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(path) || moduleId.Contains("..") || path.Contains(".."))
                return Results.BadRequest();

            var root = Path.GetFullPath(loader.ModulesRoot);
            var moduleDir = Path.GetFullPath(Path.Combine(root, moduleId));
            var rootWithSep = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            if (!moduleDir.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(moduleDir))
                return Results.NotFound();

            foreach (var versionDir in Directory.EnumerateDirectories(moduleDir).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var assetsDir = Path.GetFullPath(Path.Combine(versionDir, "assets"));
                var file = Path.GetFullPath(Path.Combine(assetsDir, path));
                var assetsWithSep = Path.TrimEndingDirectorySeparator(assetsDir) + Path.DirectorySeparatorChar;
                if (!file.StartsWith(assetsWithSep, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                    continue;

                if (!contentTypes.TryGetContentType(file, out var contentType))
                    contentType = "application/octet-stream";
                ctx.Response.Headers.CacheControl = path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                    ? "no-cache"
                    : "public, max-age=86400";
                return Results.File(file, contentType);
            }

            return Results.NotFound();
        }).AllowAnonymous();
    }

    private static PagePermissionItem[] ReadPagePermissions(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

        return types
            .Where(t => typeof(IRouteProvider).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t =>
            {
                try { return ((IRouteProvider)Activator.CreateInstance(t)!).PagePermissions; }
                catch { return []; }
            })
            .Select(r => new PagePermissionItem(r.Path, r.Permission))
            .ToArray();
    }

    private static ClientSlotItem[] ReadSlots(Assembly asm, string moduleId)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

        var collector = new ManifestSlotCollector(moduleId);
        foreach (var t in types.Where(t => typeof(IUiSlotContributor).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
        {
            try { ((IUiSlotContributor)Activator.CreateInstance(t)!).Contribute(collector); }
            catch { }
        }
        return collector.Items.ToArray();
    }

    private sealed class ManifestSlotCollector(string moduleId) : IUiSlotCollection
    {
        public List<ClientSlotItem> Items { get; } = [];

        public void Add(string slotName, Type componentType, int order = 0)
            => Add(slotName, componentType, new UiSlotOptions { Order = order });

        public void Add(string slotName, Type componentType, UiSlotOptions options)
        {
            if (string.IsNullOrWhiteSpace(slotName) || string.IsNullOrWhiteSpace(componentType.FullName))
                return;

            Items.Add(new ClientSlotItem(
                SlotName: slotName,
                ComponentTypeName: componentType.FullName,
                Order: options.Order,
                Key: options.Key,
                DisplayName: options.DisplayName,
                Description: options.Description,
                ModuleId: moduleId,
                Placement: (int)options.Placement,
                RequiredPermission: options.RequiredPermission,
                HideInWidgetList: options.HideInWidgetList,
                ColSpan: Math.Clamp(options.ColSpan, 1, 12)));
        }
    }
}

