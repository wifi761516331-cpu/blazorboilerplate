using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using BlazorBoilerplate.Abstractions.Notifications;
using BlazorBoilerplate.NotificationDelivery;
using Xunit;

namespace BlazorBoilerplate.NotificationDelivery.Tests;

public class NotificationChannelRegistryTests
{
    private static NotificationChannelRegistry Registry(params INotificationChannel[] host)
        => new(NullLogger<NotificationChannelRegistry>.Instance, host);

    [Fact]
    public void HostChannels_RegisteredWithNullModule()
    {
        var registry = Registry(new FakeChannel("signalr"), new FakeChannel("email"));

        var names = registry.GetChannelNames();

        Assert.Contains("signalr", names);
        Assert.Contains("email", names);
        Assert.Equal(2, names.Count);
    }

    [Fact]
    public void Register_ModuleChannel_IsVisibleImmediately()
    {
        var registry = Registry();
        var bChannel = new FakeChannel("wecom");

        registry.Register(bChannel, "module.b");

        Assert.Contains("wecom", registry.GetChannelNames());
    }

    [Fact]
    public void UnregisterModule_RemovesOnlyThatModulesChannels()
    {
        var registry = Registry(new FakeChannel("signalr")); // 宿主通道，moduleId=null
        registry.Register(new FakeChannel("wecom"), "module.b");
        registry.Register(new FakeChannel("dingtalk"), "module.b");
        registry.Register(new FakeChannel("email"), "module.c");

        registry.UnregisterModule("module.b");

        var names = registry.GetChannelNames();
        Assert.DoesNotContain("wecom", names);
        Assert.DoesNotContain("dingtalk", names);
        Assert.Contains("signalr", names); // 宿主通道不误伤
        Assert.Contains("email", names);   // 其它模块通道不误伤
    }

    [Fact]
    public void UnregisterModule_UnknownModule_NoThrow()
    {
        var registry = Registry(new FakeChannel("signalr"));

        registry.UnregisterModule("not-installed");

        Assert.Single(registry.GetChannelNames());
    }

    [Fact]
    public void Register_DuplicateName_ThrowsWithOwnerInfo()
    {
        var registry = Registry();
        registry.Register(new FakeChannel("wecom"), "module.a");

        var ex = Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeChannel("wecom"), "module.b"));

        Assert.Contains("wecom", ex.Message);
        Assert.Contains("module.a", ex.Message);
    }

    [Fact]
    public void Register_DuplicateName_CaseInsensitive_Throws()
    {
        var registry = Registry();
        registry.Register(new FakeChannel("WeCom"), "module.a");

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeChannel("wecom"), "module.b"));
    }

    [Fact]
    public void Register_EmptyName_Throws()
    {
        var registry = Registry();

        Assert.Throws<ArgumentException>(() => registry.Register(new FakeChannel("  ")));
    }

    [Fact]
    public async Task ConcurrentRegisterAndUnregister_NoCorruption()
    {
        var registry = Registry(new FakeChannel("signalr"));
        var errors = new ConcurrentQueue<Exception>();

        var writers = Enumerable.Range(0, 50).Select(i => Task.Run(() =>
        {
            try { registry.Register(new FakeChannel($"ch{i}"), $"module{i}"); }
            catch (Exception ex) { errors.Enqueue(ex); }
        })).ToArray();
        await Task.WhenAll(writers);

        Assert.Empty(errors);
        Assert.Equal(51, registry.GetChannelNames().Count); // signalr + 50

        // 一半模块卸载
        var unloads = Enumerable.Range(0, 25).Select(i => Task.Run(() =>
            registry.UnregisterModule($"module{i}"))).ToArray();
        await Task.WhenAll(unloads);

        Assert.Equal(26, registry.GetChannelNames().Count);
        Assert.Contains("signalr", registry.GetChannelNames());
    }

    [Fact]
    public async Task Dispatcher_SeesModuleChannel_RegisteredAtRuntime()
    {
        var registry = Registry();
        var dispatcher = new NotificationDispatcher(
            registry,
            Microsoft.Extensions.Options.Options.Create(new NotificationDeliveryOptions { DefaultChannels = ["wecom"] }),
            NullLogger<NotificationDispatcher>.Instance);

        // 尚未注册：跳过返回 0
        Assert.Equal(0, await dispatcher.NotifyAsync(
            new NotificationMessage("t", "c"), new NotificationTargets(AllUsers: true)));

        // 模块运行期注册：立即生效
        var wecom = new FakeChannel("wecom");
        registry.Register(wecom, "module.b");
        Assert.Equal(1, await dispatcher.NotifyAsync(
            new NotificationMessage("t", "c"), new NotificationTargets(AllUsers: true)));
        Assert.Equal(1, wecom.CallCount);

        // 卸载摘除：立即失效
        registry.UnregisterModule("module.b");
        Assert.Equal(0, await dispatcher.NotifyAsync(
            new NotificationMessage("t", "c"), new NotificationTargets(AllUsers: true)));
    }
}
