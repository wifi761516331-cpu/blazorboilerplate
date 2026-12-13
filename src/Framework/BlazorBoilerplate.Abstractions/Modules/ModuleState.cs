namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 模块生命周期状态。B1 实现子集（Discovered/Installed/Loading/Running/Unloading/Failed），
/// 全量状态机（隔离区、校验、审计）按设计文档在后续批次补齐。
/// </summary>
public enum ModuleState
{
    /// <summary>已发现（manifest 已读取，尚未加载）。</summary>
    Discovered = 0,

    /// <summary>已安装（程序集目录就绪，等待加载）。</summary>
    Installed = 1,

    /// <summary>加载中（ALC 创建 + ConfigureServices）。</summary>
    Loading = 2,

    /// <summary>运行中（StartAsync 已调用）。</summary>
    Running = 3,

    /// <summary>卸载中（Drain → Stop → Unload）。</summary>
    Unloading = 4,

    /// <summary>加载或运行失败。</summary>
    Failed = 5
}

/// <summary>状态迁移表（B1 子集；扩展点保留）。</summary>
public static class ModuleStateMachine
{
    private static readonly Dictionary<ModuleState, ModuleState[]> Transitions = new()
    {
        [ModuleState.Discovered] = [ModuleState.Installed, ModuleState.Loading, ModuleState.Failed],
        [ModuleState.Installed]  = [ModuleState.Loading],
        [ModuleState.Loading]    = [ModuleState.Running, ModuleState.Failed],
        [ModuleState.Running]    = [ModuleState.Unloading, ModuleState.Failed],
        [ModuleState.Unloading]  = [ModuleState.Installed, ModuleState.Failed],
        [ModuleState.Failed]     = [ModuleState.Loading]
    };

    public static bool CanMove(ModuleState from, ModuleState to) =>
        from == to || (Transitions.TryGetValue(from, out var allowed) && allowed.Contains(to));
}
