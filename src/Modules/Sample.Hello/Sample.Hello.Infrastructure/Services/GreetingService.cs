using Sample.Hello.Application;
using BlazorBoilerplate.Persistence;

namespace Sample.Hello.Infrastructure;

/// <summary>示例模块服务：由 HelloStartup.ConfigureServices 自治注册，演示模块热配置生效。</summary>
public sealed class GreetingService(ISettingsService settings) : IGreetingService
{
    public string Greet(string name)
    {
        var prefix = settings.GetStringOrDefault("hello.greetingPrefix", "你好");
        return $"{prefix}，{name}！这是来自模块自注册服务的问候。";
    }
}
