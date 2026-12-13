namespace BlazorBoilerplate.Realtime;

/// <summary>实时通知配置（配置节 BlazorBoilerplate:Realtime）。</summary>
public sealed class RealtimeOptions
{
    /// <summary>默认投递通道名，发布方未指定时使用。</summary>
    public string[] DefaultChannels { get; set; } = ["signalr"];
}
