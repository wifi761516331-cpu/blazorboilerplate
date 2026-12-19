namespace BlazorBoilerplate.NotificationDelivery;

/// <summary>实时通知配置（配置节 BlazorBoilerplate:NotificationDelivery）。</summary>
public sealed class NotificationDeliveryOptions
{
    /// <summary>默认投递通道名，发布方未指定时使用。</summary>
    public string[] DefaultChannels { get; set; } = ["signalr"];
}
