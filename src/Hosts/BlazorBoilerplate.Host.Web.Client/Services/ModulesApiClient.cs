using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>Host.Api 模块中心接口客户端（Server 直连 Host.Api / WASM 走同源 BFF 代理）。</summary>
public sealed class ModulesApiClient(HttpClient http)
{
    public async Task<ModuleListResponse?> GetModulesAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<ModuleListResponse>("api/modules", ct);

    public async Task<LoadGraphResponse?> GetLoadGraphAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<LoadGraphResponse>("api/modules/load-graph", ct);

    public async Task<(bool Ok, string FileName, byte[]? Bytes, string Error)> ExportInstalledAsync(string id, CancellationToken ct = default)
    {
        var resp = await http.GetAsync($"api/modules/{Uri.EscapeDataString(id)}/export", ct);
        if (!resp.IsSuccessStatusCode)
            return (false, "", null, await ReadMessageAsync(resp));

        var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"{id}.zip";
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        return (true, fileName, bytes, "");
    }

    public async Task<DevSourceListResponse?> GetDevSourcesAsync(CancellationToken ct = default)
    {
        try
        {
            return await http.GetFromJsonAsync<DevSourceListResponse>("api/modules/dev/sources", ct);
        }
        catch
        {
            return new DevSourceListResponse(false, []);
        }
    }

    public async Task<(bool Ok, string FileName, byte[]? Bytes, string Message)> DevPackZipAsync(
        string id, string configuration = "Debug", CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/modules/dev/pack", new { id, configuration, install = false }, ct);
        if (!resp.IsSuccessStatusCode)
            return (false, "", null, await ReadMessageAsync(resp));

        var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"{id}.zip";
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        return (true, fileName, bytes, "打包成功");
    }

    public async Task<(bool Ok, string Message)> DevPackInstallAsync(
        string id, string configuration = "Debug", CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/modules/dev/pack", new { id, configuration, install = true }, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<ModuleAuditItemDto[]> GetAuditAsync(int take = 100, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<ModuleAuditItemDto[]>($"api/modules/audit?take={take}", ct) ?? [];

    public async Task<(bool Ok, string Message)> RescanAsync(CancellationToken ct = default)
    {
        var resp = await http.PostAsync("api/modules/rescan", null, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<(bool Ok, string Message, string[] LoadedIds)> LoadAllAsync(CancellationToken ct = default)
    {
        var resp = await http.PostAsync("api/modules/load-all", null, ct);
        if (!resp.IsSuccessStatusCode)
            return (false, await ReadMessageAsync(resp), []);

        try
        {
            var data = await resp.Content.ReadFromJsonAsync<LoadAllResult>(cancellationToken: ct);
            return (true, data?.Message ?? "操作完成", data?.LoadedIds ?? []);
        }
        catch
        {
            return (true, "操作完成", []);
        }
    }

    public async Task<(bool Ok, string Message)> UploadAsync(Stream fileStream, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var content = new StreamContent(fileStream);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(content, "package", fileName);
        var resp = await http.PostAsync("api/modules/upload", form, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<(bool Ok, string Message)> LoadAsync(string id, CancellationToken ct = default)
    {
        var resp = await http.PostAsync($"api/modules/{id}/load", null, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<(bool Ok, string Message)> UnloadAsync(string id, CancellationToken ct = default)
    {
        var resp = await http.PostAsync($"api/modules/{id}/unload", null, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<ModuleSettingsResponse?> GetModuleSettingsAsync(string id, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<ModuleSettingsResponse>($"api/modules/{Uri.EscapeDataString(id)}/settings", ct);

    public async Task<(bool Ok, string Message)> SaveModuleSettingsAsync(
        string id, Dictionary<string, string> values, CancellationToken ct = default)
    {
        var resp = await http.PutAsJsonAsync($"api/modules/{Uri.EscapeDataString(id)}/settings", new { values }, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    public async Task<(bool Ok, string Message)> ResetModuleSettingsAsync(string id, CancellationToken ct = default)
    {
        var resp = await http.PostAsync($"api/modules/{Uri.EscapeDataString(id)}/settings/reset", null, ct);
        return (resp.IsSuccessStatusCode, await ReadMessageAsync(resp));
    }

    private static async Task<string> ReadMessageAsync(HttpResponseMessage resp)
    {
        try
        {
            var doc = await resp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            if (doc.TryGetProperty("message", out var msg))
                return msg.GetString() ?? "";
            if (doc.TryGetProperty("detail", out var detail))
                return detail.GetString() ?? "";
            if (doc.TryGetProperty("title", out var title))
                return title.GetString() ?? "";
        }
        catch { /* 忽略解析失败 */ }
        return resp.IsSuccessStatusCode ? "操作成功" : $"请求失败（{(int)resp.StatusCode}）";
    }

    private sealed record LoadAllResult(string[] LoadedIds, string[] Failed, string Message);
}

public sealed record ModuleListResponse(ModuleDto[] Modules, string[] LoadedOrder);

public sealed record ModulePermissionDto(string Key, string Name);

public sealed record ModuleDto(
    string Id,
    string DisplayName,
    string Version,
    string Publisher,
    string Description,
    int DisplayOrder,
    bool IsEssential,
    string[] Dependencies,
    ModulePermissionDto[] Permissions,
    string? FrontendAssembly,
    string? ConfigurationRoute,
    bool HasSettings,
    int SettingCount,
    int VersionCount,
    string State,
    string? Error,
    bool Loaded);

public sealed record LoadGraphResponse(bool IsValid, string[] Order, string[] Errors);

public sealed record DevSourceModuleDto(
    string Id,
    string DisplayName,
    string Version,
    string Description,
    string EntryAssembly,
    string? FrontendAssembly,
    bool HasFrontend,
    bool Installed);

public sealed record DevSourceListResponse(bool Available, DevSourceModuleDto[] Sources);

public sealed record ModuleAuditItemDto(
    DateTimeOffset Timestamp,
    string Action,
    string ModuleId,
    string Version,
    string Actor,
    bool Success,
    string Detail);

public sealed record ModuleSettingItemDto(
    string Key,
    string Label,
    string Description,
    string Type,
    string DefaultValue,
    string[] Options,
    string Group,
    string Value);

public sealed record ModuleSettingsResponse(
    string ModuleId,
    string DisplayName,
    string? ConfigurationRoute,
    ModuleSettingItemDto[] Settings);

