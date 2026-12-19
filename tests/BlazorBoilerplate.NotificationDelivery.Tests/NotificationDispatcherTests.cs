using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions.Notifications;
using BlazorBoilerplate.NotificationDelivery;
using Xunit;

namespace BlazorBoilerplate.NotificationDelivery.Tests;

public sealed class FakeChannel(string name, Func<NotificationMessage, NotificationTargets, Task<int>>? deliver = null)
    : INotificationChannel
{
    public string Name { get; } = name;
    public int CallCount;
    public NotificationMessage? LastNotification;
    public NotificationTargets? LastTargets;

    public Task<int> DeliverAsync(NotificationMessage notification, NotificationTargets targets,
        CancellationToken ct = default)
    {
        CallCount++;
        LastNotification = notification;
        LastTargets = targets;
        return deliver is null ? Task.FromResult(1) : deliver(notification, targets);
    }
}

public class NotificationDispatcherTests
{
    private static NotificationChannelRegistry Registry(params INotificationChannel[] channels)
        => new(NullLogger<NotificationChannelRegistry>.Instance, channels);

    private static NotificationDispatcher Dispatcher(
        NotificationChannelRegistry registry, params string[] defaults)
        => new(registry,
            Options.Create(new NotificationDeliveryOptions { DefaultChannels = defaults.Length > 0 ? defaults : ["signalr"] }),
            NullLogger<NotificationDispatcher>.Instance);

    private static readonly NotificationMessage Sample =
        new("标题", "内容", NotificationLevel.Info);

    private static readonly NotificationTargets Everyone = new(AllUsers: true);

    [Fact]
    public async Task SpecifiedChannel_OnlyInvokesThatChannel()
    {
        var a = new FakeChannel("a");
        var b = new FakeChannel("b");
        var dispatcher = Dispatcher(Registry(a, b));

        var count = await dispatcher.NotifyAsync(Sample, Everyone, channels: ["a"]);

        Assert.Equal(1, a.CallCount);
        Assert.Equal(0, b.CallCount);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task NoChannelSpecified_UsesDefault()
    {
        var signalr = new FakeChannel("signalr");
        var other = new FakeChannel("other");
        var dispatcher = Dispatcher(Registry(signalr, other));

        var count = await dispatcher.NotifyAsync(Sample, Everyone);

        Assert.Equal(1, signalr.CallCount);
        Assert.Equal(0, other.CallCount);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task UnregisteredChannel_SkippedWithoutThrow()
    {
        var a = new FakeChannel("a");
        var dispatcher = Dispatcher(Registry(a));

        var count = await dispatcher.NotifyAsync(Sample, Everyone, channels: ["missing", "a"]);

        Assert.Equal(1, a.CallCount);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ChannelFailure_Isolated_OtherChannelsStillDeliver()
    {
        var failing = new FakeChannel("fail", (_, _) => throw new InvalidOperationException("boom"));
        var ok = new FakeChannel("ok");
        var dispatcher = Dispatcher(Registry(failing, ok));

        var count = await dispatcher.NotifyAsync(Sample, Everyone, channels: ["fail", "ok"]);

        Assert.Equal(1, ok.CallCount);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task MultipleChannels_SumsDeliveredCount()
    {
        var a = new FakeChannel("a", (_, _) => Task.FromResult(3));
        var b = new FakeChannel("b", (_, _) => Task.FromResult(2));
        var dispatcher = Dispatcher(Registry(a, b));

        var count = await dispatcher.NotifyAsync(Sample, Everyone, channels: ["a", "b"]);

        Assert.Equal(5, count);
    }

    [Fact]
    public async Task EmptyDefaultChannels_ReturnsZero()
    {
        var registry = Registry();
        var dispatcher = new NotificationDispatcher(registry,
            Options.Create(new NotificationDeliveryOptions { DefaultChannels = [] }),
            NullLogger<NotificationDispatcher>.Instance);

        var count = await dispatcher.NotifyAsync(Sample, Everyone);

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task Payload_IsPassedThroughToChannel()
    {
        var a = new FakeChannel("a");
        var dispatcher = Dispatcher(Registry(a));
        var targets = new NotificationTargets(UserIds: ["u1"], Roles: ["admin"]);
        var notification = new NotificationMessage("T", "C", NotificationLevel.Warning, "cat", "/x");

        await dispatcher.NotifyAsync(notification, targets, channels: ["a"]);

        Assert.Same(notification, a.LastNotification);
        Assert.Same(targets, a.LastTargets);
    }
}
