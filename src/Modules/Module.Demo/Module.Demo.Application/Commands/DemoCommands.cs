using System.Text.Json;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Module.Demo.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace Module.Demo.Application;

public sealed class DemoItemDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public int Priority { get; set; }
    public bool IsEnabled { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ModifiedAtUtc { get; set; }
}

public sealed record DemoStatsDto(int Total, int Enabled, int Disabled, int Categories, string[] CategoryList, int EventCount, string? LastEvent, bool CsvExportEnabled = true);

// ── Commands ──
public sealed record CreateDemoItemCommand(string Code, string Title, string Category, string? Description, int Priority, bool IsEnabled, string Actor) : ICommand<DemoItemDto>;
public sealed record UpdateDemoItemCommand(Guid Id, string Title, string Category, string? Description, int Priority, bool IsEnabled, string Actor) : ICommand<DemoItemDto>;
public sealed record ToggleDemoItemCommand(Guid Id, bool IsEnabled, string Actor) : ICommand<DemoItemDto>;
public sealed record DeleteDemoItemCommand(Guid Id, string Actor) : ICommand<bool>;
public sealed record PingDemoChannelBusCommand(string Actor) : ICommand;

internal static class DemoMapper
{
    public static DemoItemDto ToDto(DemoItem x) => x.Adapt<DemoItemDto>();
}

public sealed class CreateDemoItemHandler(IDemoDbContext db, IChannelBus bus) : ICommandHandler<CreateDemoItemCommand, DemoItemDto>
{
    public async Task<DemoItemDto> HandleAsync(CreateDemoItemCommand cmd, CancellationToken ct = default)
    {
        var entity = DemoItem.Create(cmd.Code, cmd.Title, cmd.Category, cmd.Description, cmd.Priority, cmd.IsEnabled, cmd.Actor);
        if (await db.Items.AnyAsync(x => x.Code == entity.Code, ct))
            throw new DomainRuleException($"编码「{entity.Code}」已存在，请使用其他编码。");
        db.Items.Add(entity);
        await db.SaveChangesAsync(ct);
        await PublishEventAsync(bus, "created", entity.Code, entity.Title, cmd.Actor, ct);
        return DemoMapper.ToDto(entity);
    }

    internal static Task PublishEventAsync(IChannelBus bus, string action, string code, string title, string actor, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { action, code, title, actor, atUtc = DateTime.UtcNow });
        return bus.PublishAsync("sf:demo/item-changed", payload, ct);
    }
}

public sealed class UpdateDemoItemHandler(IDemoDbContext db, IChannelBus bus) : ICommandHandler<UpdateDemoItemCommand, DemoItemDto>
{
    public async Task<DemoItemDto> HandleAsync(UpdateDemoItemCommand cmd, CancellationToken ct = default)
    {
        var entity = await db.Items.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct)
            ?? throw new DomainRuleException("示例记录不存在或已被删除。");
        entity.Update(cmd.Title, cmd.Category, cmd.Description, cmd.Priority, cmd.IsEnabled);
        await db.SaveChangesAsync(ct);
        await CreateDemoItemHandler.PublishEventAsync(bus, "updated", entity.Code, entity.Title, cmd.Actor, ct);
        return DemoMapper.ToDto(entity);
    }
}

public sealed class ToggleDemoItemHandler(IDemoDbContext db, IChannelBus bus) : ICommandHandler<ToggleDemoItemCommand, DemoItemDto>
{
    public async Task<DemoItemDto> HandleAsync(ToggleDemoItemCommand cmd, CancellationToken ct = default)
    {
        var entity = await db.Items.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct)
            ?? throw new DomainRuleException("示例记录不存在或已被删除。");
        entity.SetEnabled(cmd.IsEnabled);
        await db.SaveChangesAsync(ct);
        await CreateDemoItemHandler.PublishEventAsync(bus, cmd.IsEnabled ? "enabled" : "disabled", entity.Code, entity.Title, cmd.Actor, ct);
        return DemoMapper.ToDto(entity);
    }
}

public sealed class DeleteDemoItemHandler(IDemoDbContext db, IChannelBus bus) : ICommandHandler<DeleteDemoItemCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteDemoItemCommand cmd, CancellationToken ct = default)
    {
        var entity = await db.Items.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct);
        if (entity is null) return false;
        db.Items.Remove(entity);
        await db.SaveChangesAsync(ct);
        await CreateDemoItemHandler.PublishEventAsync(bus, "deleted", entity.Code, entity.Title, cmd.Actor, ct);
        return true;
    }
}

public sealed class PingDemoChannelBusHandler(IChannelBus bus) : ICommandHandler<PingDemoChannelBusCommand>
{
    public Task HandleAsync(PingDemoChannelBusCommand cmd, CancellationToken ct = default) =>
        CreateDemoItemHandler.PublishEventAsync(bus, "ping", "BUS-PING", "手动触发 ChannelBus 演示事件", cmd.Actor, ct);
}

/// <summary>演示 IChannelBus 订阅端：记录模块内发布的事件次数与最新摘要。</summary>
public sealed class DemoEventTracker
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public string? LastSummary { get; private set; }

    public void Record(string summary)
    {
        Interlocked.Increment(ref _count);
        LastSummary = summary;
    }
}
