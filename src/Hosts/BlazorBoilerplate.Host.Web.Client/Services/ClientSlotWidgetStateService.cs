using System.Net.Http.Json;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>
/// 双端（Server / WASM）插槽部件运行时状态服务（按当前登录用户 ID 隔离持久化）：
/// 读写 <c>GET/PUT /api/settings/my/dashboard</c>，保存该用户的部件显隐、12 列宽度、排序与可视化预览开关。
/// </summary>
public sealed class ClientSlotWidgetStateService(IHttpClientFactory httpClientFactory) : ISlotWidgetStateService
{
    private const string Endpoint = "api/settings/my/dashboard";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private bool _loaded;
    private readonly HashSet<string> _disabledKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _orderOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _spanOverrides = new(StringComparer.OrdinalIgnoreCase);

    public bool PreviewZones { get; private set; }
    public event Action? Changed;

    private sealed class PreferenceResponse
    {
        public string? Value { get; set; }
    }

    private sealed class DashboardPreferencePayload
    {
        public string[] DisabledKeys { get; set; } = [];
        public Dictionary<string, int> OrderOverrides { get; set; } = [];
        public Dictionary<string, int> SpanOverrides { get; set; } = [];
        public bool PreviewZones { get; set; }
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var http = httpClientFactory.CreateClient("api");
            var resp = await http.GetDataAsync<PreferenceResponse>(Endpoint, ct);
            if (string.IsNullOrWhiteSpace(resp?.Value))
                return;

            var payload = JsonSerializer.Deserialize<DashboardPreferencePayload>(resp.Value, JsonOptions);
            if (payload is null)
                return;

            _disabledKeys.Clear();
            foreach (var k in payload.DisabledKeys)
            {
                if (!string.IsNullOrWhiteSpace(k))
                    _disabledKeys.Add(k);
            }

            _orderOverrides.Clear();
            foreach (var kv in payload.OrderOverrides)
                _orderOverrides[kv.Key] = kv.Value;

            _spanOverrides.Clear();
            foreach (var kv in payload.SpanOverrides)
                _spanOverrides[kv.Key] = Math.Clamp(kv.Value, 1, 12);

            PreviewZones = payload.PreviewZones;
            Changed?.Invoke();
        }
        catch
        {
            // 未登录或设置模块未加载时保持默认全部启用
        }
    }

    public bool IsEnabled(string widgetKey) => !_disabledKeys.Contains(widgetKey);

    public int GetEffectiveOrder(string widgetKey, int defaultOrder) =>
        _orderOverrides.TryGetValue(widgetKey, out var custom) ? custom : defaultOrder;

    public int GetEffectiveColSpan(string widgetKey, int defaultColSpan) =>
        _spanOverrides.TryGetValue(widgetKey, out var custom) ? Math.Clamp(custom, 1, 12) : Math.Clamp(defaultColSpan, 1, 12);

    public Task<bool> SetEnabledAsync(string widgetKey, bool enabled, CancellationToken ct = default)
    {
        if (enabled)
            _disabledKeys.Remove(widgetKey);
        else
            _disabledKeys.Add(widgetKey);

        Changed?.Invoke();
        return PersistAsync(ct);
    }

    public Task<bool> SetOrderAsync(string widgetKey, int? order, CancellationToken ct = default)
    {
        if (order is null)
            _orderOverrides.Remove(widgetKey);
        else
            _orderOverrides[widgetKey] = order.Value;

        Changed?.Invoke();
        return PersistAsync(ct);
    }

    public Task<bool> SetColSpanAsync(string widgetKey, int? colSpan, CancellationToken ct = default)
    {
        if (colSpan is null)
            _spanOverrides.Remove(widgetKey);
        else
            _spanOverrides[widgetKey] = Math.Clamp(colSpan.Value, 1, 12);

        Changed?.Invoke();
        return PersistAsync(ct);
    }

    public Task<bool> ResetOverridesAsync(IEnumerable<string> widgetKeys, CancellationToken ct = default)
    {
        foreach (var key in widgetKeys)
        {
            _disabledKeys.Remove(key);
            _orderOverrides.Remove(key);
            _spanOverrides.Remove(key);
        }

        Changed?.Invoke();
        return PersistAsync(ct);
    }

    public void TogglePreviewZones(bool? enabled = null)
    {
        var next = enabled ?? !PreviewZones;
        if (PreviewZones == next)
            return;
        PreviewZones = next;
        Changed?.Invoke();
        _ = PersistAsync(CancellationToken.None);
    }

    private async Task<bool> PersistAsync(CancellationToken ct)
    {
        try
        {
            var payload = new DashboardPreferencePayload
            {
                DisabledKeys = _disabledKeys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray(),
                OrderOverrides = new Dictionary<string, int>(_orderOverrides, StringComparer.OrdinalIgnoreCase),
                SpanOverrides = new Dictionary<string, int>(_spanOverrides, StringComparer.OrdinalIgnoreCase),
                PreviewZones = PreviewZones
            };
            var json = JsonSerializer.Serialize(payload, JsonOptions);
            var http = httpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync(Endpoint, new { value = json }, JsonOptions, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
