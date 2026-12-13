using BlazorBoilerplate.Core;

namespace Platform.Settings.Domain;

/// <summary>域事件：某项设置被更新（过去时命名，模块间可订阅，如缓存失效/审计）。</summary>
public sealed record SettingUpdated(string Key, string Value, DateTimeOffset OccurredOnUtc) : IDomainEvent
{
    public SettingUpdated(string key, string value) : this(key, value, DateTimeOffset.UtcNow) { }
}
