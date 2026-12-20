using System.Security.Claims;
using Mapster;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.EntityFrameworkCore;
using Module.Demo.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.EventBus;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Module.Demo.Controllers;

/// <summary>
/// 开发示例模块 REST API（演示 [RequirePermission] 声明式权限、OData 查询、CQRS 命令分发、CSV 导出与 ChannelBus 事件）。
/// </summary>
[ApiController]
[Route("api/demo")]
public sealed class DemoController(
    IDemoDbContext db,
    IDispatcher dispatcher,
    DistributedEventDemoStore distributedEvents,
    IDistributedEventBus? eventBus = null) : PlatformControllerBase
{
    private string CurrentActor =>
        User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "anonymous";

    [HttpGet("items")]
    [RequirePermission("Demo.Read")]
    public async Task<ActionResult<ApiResult<PagedResult<DemoItemDto>>>> List(
        ODataQueryOptions<DemoItemDto> odata,
        CancellationToken ct = default)
    {
        var paged = await db.Items.AsNoTracking()
            .OrderBy(x => x.Priority)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ProjectToType<DemoItemDto>()
            .ToODataPagedResultAsync(odata, ct: ct);
        return SuccessPage(paged);
    }

    [HttpGet("stats")]
    [RequirePermission("Demo.Read")]
    public async Task<ActionResult<ApiResult<DemoStatsDto>>> Stats(CancellationToken ct = default)
        => Success(await dispatcher.QueryAsync<GetDemoStatsQuery, DemoStatsDto>(new GetDemoStatsQuery(), ct));

    public sealed record CreateInput(string Code, string Title, string Category, string? Description, int Priority = 50, bool IsEnabled = true);
    public sealed record UpdateInput(string Title, string Category, string? Description, int Priority = 50, bool IsEnabled = true);
    public sealed record ToggleInput(bool IsEnabled);

    [HttpPost("items")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult<DemoItemDto>>> Create([FromBody] CreateInput input, CancellationToken ct = default)
    {
        try
        {
            var created = await dispatcher.SendAsync<CreateDemoItemCommand, DemoItemDto>(
                new CreateDemoItemCommand(input.Code, input.Title, input.Category, input.Description, input.Priority, input.IsEnabled, CurrentActor), ct);
            return Success(created);
        }
        catch (DomainRuleException ex)
        {
            return Fail<DemoItemDto>(ex.Message);
        }
    }

    [HttpPut("items/{id:guid}")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult<DemoItemDto>>> Update(Guid id, [FromBody] UpdateInput input, CancellationToken ct = default)
    {
        try
        {
            var updated = await dispatcher.SendAsync<UpdateDemoItemCommand, DemoItemDto>(
                new UpdateDemoItemCommand(id, input.Title, input.Category, input.Description, input.Priority, input.IsEnabled, CurrentActor), ct);
            return Success(updated);
        }
        catch (DomainRuleException ex)
        {
            return Fail<DemoItemDto>(ex.Message);
        }
    }

    [HttpPatch("items/{id:guid}/status")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult<DemoItemDto>>> Toggle(Guid id, [FromBody] ToggleInput input, CancellationToken ct = default)
    {
        try
        {
            var updated = await dispatcher.SendAsync<ToggleDemoItemCommand, DemoItemDto>(new ToggleDemoItemCommand(id, input.IsEnabled, CurrentActor), ct);
            return Success(updated);
        }
        catch (DomainRuleException ex)
        {
            return Fail<DemoItemDto>(ex.Message);
        }
    }

    [HttpDelete("items/{id:guid}")]
    [RequirePermission("Demo.Delete")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct = default)
    {
        var ok = await dispatcher.SendAsync<DeleteDemoItemCommand, bool>(new DeleteDemoItemCommand(id, CurrentActor), ct);
        return ok ? Success() : Fail("示例记录不存在或已被删除。", StatusCodes.Status404NotFound);
    }

    [HttpGet("export")]
    [RequirePermission("Demo.Export")]
    public async Task<IActionResult> ExportCsv(CancellationToken ct = default)
    {
        var file = await dispatcher.QueryAsync<ExportDemoCsvQuery, DemoCsvExportDto>(new ExportDemoCsvQuery(), ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost("ping-bus")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult>> PingChannelBus(CancellationToken ct = default)
    {
        await dispatcher.SendAsync(new PingDemoChannelBusCommand(CurrentActor), ct);
        return Success("已向 sf:demo/item-changed 发布演示事件");
    }

    /// <summary>查询 Demo 模块通过分布式事件总线（CAP + Redis + PostgreSQL）消费到的文件上传事件。</summary>
    [HttpGet("distributed-events")]
    [RequirePermission("Demo.Read")]
    public ActionResult<ApiResult<object>> DistributedEvents()
    {
        var items = distributedEvents.Snapshot();
        return Success<object>(new
        {
            mode = eventBus?.Mode ?? "disabled",
            currentPod = Environment.MachineName,
            count = items.Count,
            events = items
        });
    }
}
