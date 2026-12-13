namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>模块生命周期操作审计条目（上传 / 扫描 / 加载 / 卸载）。</summary>
public sealed record ModuleAuditEntry(
    DateTimeOffset Timestamp,
    string Action,
    string ModuleId,
    string Version,
    string Actor,
    bool Success,
    string Detail);

/// <summary>线程安全的进程内模块操作审计日志（保留最近 200 条，blazorboilerplate 同款语义）。</summary>
public sealed class ModuleAuditLog
{
    private const int MaxEntries = 200;
    private readonly object _lock = new();
    private readonly LinkedList<ModuleAuditEntry> _entries = new();

    public void Record(string action, string moduleId, string version, string actor, bool success, string detail = "")
    {
        var entry = new ModuleAuditEntry(DateTimeOffset.UtcNow, action, moduleId, version, actor, success, detail);
        lock (_lock)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > MaxEntries)
                _entries.RemoveLast();
        }
    }

    public IReadOnlyList<ModuleAuditEntry> Recent(int take = 100)
    {
        lock (_lock)
        {
            return _entries.Take(Math.Clamp(take, 1, MaxEntries)).ToArray();
        }
    }
}

