using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BlazorBoilerplate.Abstractions;

/// <summary>前端调用后端 API 返回失败或业务错误时抛出的统一异常。</summary>
public sealed class ApiRequestException(string message, HttpStatusCode statusCode) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

/// <summary>
/// 跨端（Server / WASM）统一 API 调用扩展：自动解包 <see cref="ApiResult"/> / <see cref="ApiResult{T}"/> / <see cref="PagedResult{T}"/>
/// 并统一提取错误信息，消除各页面重复的 ReadErrorAsync 样板代码。
/// </summary>
public static class ApiHttpClientExtensions
{
    public static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<ApiResult<T>> GetApiAsync<T>(this HttpClient client, string url, CancellationToken ct = default)
    {
        using var resp = await client.GetAsync(url, ct);
        return await ReadResultAsync<T>(resp, ct);
    }

    public static async Task<T?> GetDataAsync<T>(this HttpClient client, string url, CancellationToken ct = default)
    {
        using var resp = await client.GetAsync(url, ct);
        var result = await ReadResultAsync<T>(resp, ct);
        if (!result.Success)
            throw new ApiRequestException(result.Message, resp.StatusCode);
        return result.Data;
    }

    public static async Task<PagedResult<T>> GetPagedAsync<T>(this HttpClient client, string url, CancellationToken ct = default)
    {
        using var resp = await client.GetAsync(url, ct);
        var result = await ReadResultAsync<PagedResult<T>>(resp, ct);
        if (!result.Success)
            throw new ApiRequestException(result.Message, resp.StatusCode);
        return result.Data ?? PagedResult<T>.Empty();
    }

    public static async Task<ApiResult> PostApiAsync(this HttpClient client, string url, object? body = null, CancellationToken ct = default)
    {
        using var resp = body is null
            ? await client.PostAsync(url, null, ct)
            : await client.PostAsJsonAsync(url, body, WebJsonOptions, ct);
        return await ReadResultAsync(resp, ct);
    }

    public static async Task<ApiResult<T>> PostApiAsync<T>(this HttpClient client, string url, object? body = null, CancellationToken ct = default)
    {
        using var resp = body is null
            ? await client.PostAsync(url, null, ct)
            : await client.PostAsJsonAsync(url, body, WebJsonOptions, ct);
        return await ReadResultAsync<T>(resp, ct);
    }

    public static async Task<ApiResult> PutApiAsync(this HttpClient client, string url, object? body = null, CancellationToken ct = default)
    {
        using var resp = body is null
            ? await client.PutAsync(url, null, ct)
            : await client.PutAsJsonAsync(url, body, WebJsonOptions, ct);
        return await ReadResultAsync(resp, ct);
    }

    public static async Task<ApiResult<T>> PutApiAsync<T>(this HttpClient client, string url, object? body = null, CancellationToken ct = default)
    {
        using var resp = body is null
            ? await client.PutAsync(url, null, ct)
            : await client.PutAsJsonAsync(url, body, WebJsonOptions, ct);
        return await ReadResultAsync<T>(resp, ct);
    }

    public static async Task<ApiResult> DeleteApiAsync(this HttpClient client, string url, CancellationToken ct = default)
    {
        using var resp = await client.DeleteAsync(url, ct);
        return await ReadResultAsync(resp, ct);
    }

    public static async Task<string> ReadApiErrorAsync(this HttpResponseMessage response, CancellationToken ct = default)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body))
            return $"HTTP {(int)response.StatusCode}";

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("message", out var msg) && !string.IsNullOrWhiteSpace(msg.GetString()))
                    return msg.GetString()!;
                if (root.TryGetProperty("error", out var err) && !string.IsNullOrWhiteSpace(err.GetString()))
                    return err.GetString()!;
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
                {
                    var list = errors.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrWhiteSpace(s));
                    var joined = string.Join("；", list);
                    if (!string.IsNullOrWhiteSpace(joined)) return joined;
                }
                if (root.TryGetProperty("title", out var title) && !string.IsNullOrWhiteSpace(title.GetString()))
                    return title.GetString()!;
            }
        }
        catch { /* 非 JSON 响应体 */ }

        return $"HTTP {(int)response.StatusCode}：{body}";
    }

    private static async Task<ApiResult> ReadResultAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (!resp.IsSuccessStatusCode)
            return ApiResult.Fail(await resp.ReadApiErrorAsync(ct), (int)resp.StatusCode);

        if (resp.StatusCode == HttpStatusCode.NoContent)
            return ApiResult.Ok();

        var body = await resp.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body))
            return ApiResult.Ok();

        try
        {
            var wrapped = JsonSerializer.Deserialize<ApiResult>(body, WebJsonOptions);
            if (wrapped is not null && (wrapped.Success || wrapped.Code != 0))
                return wrapped;
        }
        catch { /* 兼容非包装 200 响应 */ }

        return ApiResult.Ok();
    }

    private static async Task<ApiResult<T>> ReadResultAsync<T>(HttpResponseMessage resp, CancellationToken ct)
    {
        if (!resp.IsSuccessStatusCode)
            return ApiResult<T>.Fail(await resp.ReadApiErrorAsync(ct), (int)resp.StatusCode);

        if (resp.StatusCode == HttpStatusCode.NoContent)
            return ApiResult<T>.Ok(default);

        var body = await resp.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body))
            return ApiResult<T>.Ok(default);

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("success", out _) &&
                doc.RootElement.TryGetProperty("code", out _))
            {
                var wrapped = JsonSerializer.Deserialize<ApiResult<T>>(body, WebJsonOptions);
                if (wrapped is not null)
                    return wrapped;
            }

            // 兼容尚未切换包装的端点，直接反序列化为 T
            var direct = JsonSerializer.Deserialize<T>(body, WebJsonOptions);
            return ApiResult<T>.Ok(direct);
        }
        catch (Exception ex)
        {
            return ApiResult<T>.Fail($"响应解析失败：{ex.Message}", (int)resp.StatusCode);
        }
    }
}

