using System.Security.Claims;
using Mapster;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.EntityFrameworkCore;
using Module.Demo.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Distributed;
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
    IDistributedEventBus? eventBus = null,
    IDistributedLock? distributedLock = null,
    IDistributedIdempotencyStore? idempotencyStore = null,
    IHttpClientFactory? httpClientFactory = null) : PlatformControllerBase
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

    /// <summary>演示 Redis 分布式锁（并发抢占资源互斥）。</summary>
    [HttpPost("distributed-lock-test")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult<object>>> TestDistributedLock(
        [FromQuery] string resource = "demo-resource",
        [FromQuery] int holdMs = 300,
        CancellationToken ct = default)
    {
        if (distributedLock is null)
            return Fail<object>("分布式锁服务未注册");

        holdMs = Math.Clamp(holdMs, 0, 5000);
        await using var handle = await distributedLock.TryAcquireAsync(
            resource,
            expiry: TimeSpan.FromSeconds(10),
            waitTimeout: TimeSpan.FromMilliseconds(500),
            ct);

        if (handle is null)
        {
            return Fail<object>($"资源 {resource} 正在被其他节点占用，获取锁超时", StatusCodes.Status409Conflict);
        }

        if (holdMs > 0)
            await Task.Delay(holdMs, ct);

        return Success<object>(new
        {
            mode = distributedLock.Mode,
            resource,
            lockToken = handle.LockToken,
            pod = Environment.MachineName,
            heldMs = holdMs
        });
    }

    /// <summary>演示消费端业务幂等去重（重复传入相同 key 仅首次执行）。</summary>
    [HttpPost("idempotency-test")]
    [RequirePermission("Demo.Write")]
    public async Task<ActionResult<ApiResult<object>>> TestIdempotency(
        [FromQuery] string key,
        CancellationToken ct = default)
    {
        if (idempotencyStore is null)
            return Fail<object>("幂等存储服务未注册");
        if (string.IsNullOrWhiteSpace(key))
            return Fail<object>("请传入幂等键 key");

        var executed = await idempotencyStore.ExecuteOnceAsync(
            $"demo:api:{key.Trim()}",
            TimeSpan.FromMinutes(10),
            _ => Task.CompletedTask,
            ct);

        return Success<object>(new
        {
            mode = idempotencyStore.Mode,
            key = key.Trim(),
            firstExecution = executed,
            pod = Environment.MachineName,
            message = executed ? "首次执行成功，已记录幂等键" : "检测到重复请求，已幂等跳过"
        });
    }

    private static readonly Dictionary<string, string> AllowedPingTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["worker"] = "http://bb-api-worker:5100/health/live",
        ["self"] = "http://127.0.0.1:5100/health/live"
    };

    /// <summary>演示跨服务弹性同步 HTTP 调用（白名单目标防 SSRF + OpenTelemetry 跨服务 Trace 透传 + 超时/重试/熔断）。</summary>
    [HttpGet("resilient-ping")]
    [RequirePermission("Demo.Read")]
    public async Task<ActionResult<ApiResult<object>>> ResilientPing(
        [FromQuery] string target = "worker",
        CancellationToken ct = default)
    {
        if (httpClientFactory is null)
            return Fail<object>("HttpClientFactory 未注册");

        if (!AllowedPingTargets.TryGetValue(target.Trim(), out var targetUrl))
            return Fail<object>($"不支持的目标服务 '{target}'，仅允许：{string.Join(", ", AllowedPingTargets.Keys)}");

        var client = httpClientFactory.CreateClient("internal-service");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var resp = await client.GetAsync(targetUrl, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        sw.Stop();

        return Success<object>(new
        {
            callerPod = Environment.MachineName,
            target = target.Trim(),
            targetUrl,
            statusCode = (int)resp.StatusCode,
            body,
            elapsedMs = sw.ElapsedMilliseconds,
            traceId = System.Diagnostics.Activity.Current?.TraceId.ToString()
        });
    }
}
