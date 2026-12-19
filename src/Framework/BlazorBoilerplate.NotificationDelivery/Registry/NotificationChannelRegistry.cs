using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.Notifications;

namespace BlazorBoilerplate.NotificationDelivery;

/// <summary>
/// 投递通道注册表（宿主单例）：ConcurrentDictionary 按通道名记账，记录通道归属 moduleId。
/// - 宿主内置通道 moduleId=null（不随模块卸载）
/// - 模块自带通道 moduleId=模块 Id，卸载时按 moduleId 精确摘除，避免旧 ALC 被单例钉住
/// 注册重名抛清晰异常，不静默覆盖。
/// </summary>
public sealed class NotificationChannelRegistry : INotificationChannelRegistry
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<NotificationChannelRegistry> _logger;

    /// <summary>
    /// hostChannels = 宿主级通道（内置 SignalR + AddNotificationChannel&lt;T&gt; 注册的），
    /// 构造时以 moduleId=null 注册，不随模块卸载。模块运行期通道走 Register(channel, moduleId) 动态加入。
    /// </summary>
    public NotificationChannelRegistry(
        ILogger<NotificationChannelRegistry> logger,
        IEnumerable<INotificationChannel>? hostChannels = null)
    {
        _logger = logger;
        foreach (var channel in hostChannels ?? [])
            Register(channel, moduleId: null);
    }

    private sealed record Entry(INotificationChannel Channel, string? ModuleId);

    public void Register(INotificationChannel channel, string? moduleId = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var name = channel.Name;
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("通道 Name 不能为空。", nameof(channel));

        var entry = new Entry(channel, moduleId);
        if (!_entries.TryAdd(name, entry))
        {
            var owner = _entries.TryGetValue(name, out var existing) ? existing.ModuleId ?? "宿主" : "未知";
            throw new InvalidOperationException(
                $"投递通道 '{name}' 已由 {owner} 注册，不能重复注册（模块 {moduleId ?? "宿主"}）。");
        }
        _logger.LogInformation("投递通道 {Name} 已注册（归属 {Owner}）", name, moduleId ?? "宿主");
    }

    public void UnregisterModule(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId)) return;
        var removed = 0;
        foreach (var pair in _entries)
        {
            if (string.Equals(pair.Value.ModuleId, moduleId, StringComparison.Ordinal) &&
                _entries.TryRemove(pair.Key, out _))
                removed++;
        }
        if (removed > 0)
            _logger.LogInformation("模块 {ModuleId} 卸载，已摘除 {Count} 个投递通道", moduleId, removed);
    }

    public IReadOnlyCollection<string> GetChannelNames()
        => _entries.Keys.ToArray();

    /// <summary>供 Dispatcher 读取当前通道快照（值元组：通道名 + 通道实例）。</summary>
    internal IReadOnlyCollection<KeyValuePair<string, INotificationChannel>> Snapshot()
        => _entries.Select(p => new KeyValuePair<string, INotificationChannel>(p.Key, p.Value.Channel)).ToArray();

    /// <summary>供 Dispatcher 按名解析单个通道（不存在返回 null）。</summary>
    internal INotificationChannel? Resolve(string name)
        => _entries.TryGetValue(name, out var entry) ? entry.Channel : null;
}
