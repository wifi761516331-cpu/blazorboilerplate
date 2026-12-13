namespace BlazorBoilerplate.Abstractions.Notifications;

/// <summary>
/// 通道注册表（扩展方依赖）：模块/宿主据此注册自己的投递通道，按 moduleId 记账，
/// 模块卸载时批量摘除。注册即插即用，无需改宿主代码。
/// 由宿主根 provider 解析并桥接给模块容器（禁止用请求 Scope provider）。
/// </summary>
public interface INotificationChannelRegistry
{
    /// <param name="moduleId">所属模块 Id；宿主内置通道传 null。</param>
    void Register(INotificationChannel channel, string? moduleId = null);

    /// <summary>摘除指定模块注册的全部通道（卸载路径调用）。</summary>
    void UnregisterModule(string moduleId);

    /// <summary>快照当前已注册通道名（供管理界面动态展示，避免硬编码枚举）。</summary>
    IReadOnlyCollection<string> GetChannelNames();
}
