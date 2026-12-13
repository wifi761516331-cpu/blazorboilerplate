namespace Platform.Apps.Domain;

/// <summary>可操作模块卡片（值对象，由模块目录投影而来，无持久化）。</summary>
public sealed record OperableApp(
    string Id,
    string Name,
    string Description,
    string Icon,
    string Path,
    int PermissionCount);
