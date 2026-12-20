using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Tasks.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Controllers;

/// <summary>
/// 定时任务 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。
/// 端点由 TasksApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧走 ODataQuery + ODataQueryOptions；命令侧走 CQRS Dispatcher 管线。
/// </summary>
[RequirePermission("Tasks.Read")]
public sealed class TasksController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>任务分页列表（OData $filter/$orderby/$skip/$top）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<TaskDto>>>> List(
        ODataQueryOptions<TaskDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<TaskDto>, PagedResult<TaskDto>>(new(odata), ct));

    /// <summary>获取定时任务模块当前热配置。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<TaskConfigDto>>> Config(CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<GetTaskConfigQuery, TaskConfigDto>(new(), ct));

    /// <summary>获取全部已注册的内置作业元数据。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<IReadOnlyList<TaskJobDescriptor>>>> Jobs(CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<ListTaskJobsQuery, IReadOnlyList<TaskJobDescriptor>>(new(), ct));

    /// <summary>实时校验 Cron 表达式并预览未来若干次触发时间（UTC）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<CronPreviewResult>>> CronPreview(
        [FromQuery] string cron = "",
        [FromQuery] int count = 5,
        CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<PreviewCronQuery, CronPreviewResult>(new(cron, count), ct));

    /// <summary>创建任务。</summary>
    [HttpPost]
    [RequirePermission("Tasks.Manage")]
    public async Task<ActionResult<ApiResult<CreateTaskResult>>> Create([FromBody] CreateInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateTaskCommand, Guid>(new CreateTaskCommand(
            input.Name,
            input.JobName,
            input.Cron,
            input.Enabled,
            input.Description,
            input.Payload,
            input.TimeoutSeconds,
            input.MaxRetries,
            input.DisallowConcurrent), ct);
        return Success(new CreateTaskResult(id));
    }

    /// <summary>编辑任务（名称 / Cron / 描述 / 参数 / 执行策略）。</summary>
    [HttpPut]
    [RequirePermission("Tasks.Manage")]
    public async Task<ActionResult<ApiResult>> Update(Guid id, [FromBody] UpdateInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new UpdateTaskCommand(
            id,
            input.Name,
            input.Cron,
            input.Description,
            input.Payload,
            input.TimeoutSeconds,
            input.MaxRetries,
            input.DisallowConcurrent), ct);
        return Success();
    }

    /// <summary>启停任务。</summary>
    [HttpPost]
    [RequirePermission("Tasks.Manage")]
    public async Task<ActionResult<ApiResult>> Toggle(Guid id, [FromBody] ToggleInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new ToggleTaskCommand(id, input.Enabled), ct);
        return Success();
    }

    /// <summary>手动立即执行（返回执行历史 Id）。</summary>
    [HttpPost]
    [RequirePermission("Tasks.Run")]
    public async Task<ActionResult<ApiResult<RunTaskResult>>> Run(Guid id, CancellationToken ct)
    {
        var runId = await dispatcher.SendAsync<RunTaskNowCommand, Guid>(new RunTaskNowCommand(id), ct);
        return Success(new RunTaskResult(runId));
    }

    /// <summary>删除任务（连同执行历史）。</summary>
    [HttpDelete]
    [RequirePermission("Tasks.Manage")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        var exists = await dispatcher.SendAsync<DeleteTaskCommand, bool>(new DeleteTaskCommand(id), ct);
        if (!exists)
            return Fail("任务不存在或已被删除。", StatusCodes.Status404NotFound);
        return Success();
    }

    public sealed record CreateInput(
        string Name,
        string JobName,
        string Cron,
        bool Enabled = true,
        string? Description = null,
        string? Payload = null,
        int TimeoutSeconds = 60,
        int MaxRetries = 0,
        bool DisallowConcurrent = true);

    public sealed record UpdateInput(
        string Name,
        string Cron,
        string? Description = null,
        string? Payload = null,
        int TimeoutSeconds = 60,
        int MaxRetries = 0,
        bool DisallowConcurrent = true);
    public sealed record ToggleInput(bool Enabled);
    public sealed record CreateTaskResult(Guid Id);
    public sealed record RunTaskResult(Guid RunId);
}
