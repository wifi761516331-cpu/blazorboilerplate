using System.Net.Http.Json;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>Host.Api 首装向导接口客户端（Server 直连 / WASM 走同源 BFF 代理）。</summary>
public sealed class SetupApiClient(HttpClient http)
{
    public async Task<SetupStatus?> GetStatusAsync(CancellationToken ct = default)
    {
        var resp = await http.GetAsync("api/setup/status", ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<SetupStatus>(ct);
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(string provider, string connectionString, CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/setup/test-connection", new { provider, connectionString }, ct);
        return await ReadResultAsync(resp);
    }

    public async Task<(bool Ok, string Message)> CompleteAsync(string provider, string connectionString, string adminEmail, string adminPassword, CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/setup/complete",
            new { provider, connectionString, adminEmail, adminPassword }, ct);
        return await ReadResultAsync(resp);
    }

    public async Task<SetupProgress?> GetProgressAsync(CancellationToken ct = default)
    {
        try
        {
            return await http.GetFromJsonAsync<SetupProgress>("api/setup/progress", ct);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(bool, string)> ReadResultAsync(HttpResponseMessage resp)
    {
        try
        {
            var doc = await resp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var ok = doc.TryGetProperty("ok", out var okEl) && okEl.ValueKind == System.Text.Json.JsonValueKind.True;
            var msg = doc.TryGetProperty("message", out var msgEl) ? msgEl.GetString() ?? "" : "";
            return (resp.IsSuccessStatusCode && ok, msg);
        }
        catch
        {
            return (resp.IsSuccessStatusCode, resp.IsSuccessStatusCode ? "操作成功" : $"请求失败（{(int)resp.StatusCode}）");
        }
    }
}

public sealed record SetupStatus(bool Installed, string? Provider, DateTimeOffset? CompletedAt);

public sealed record SetupProgress(bool Running, int Percent, string Stage, bool Success, string? Error);

