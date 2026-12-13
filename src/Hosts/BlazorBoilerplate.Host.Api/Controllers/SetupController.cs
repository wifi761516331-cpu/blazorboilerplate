using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using BlazorBoilerplate.ModuleRuntime;
using BlazorBoilerplate.Persistence;

namespace BlazorBoilerplate.Host.Api.Controllers;

/// <summary>
/// 首装向导 API：状态查询 / 连接测试 / 完成安装（进度可轮询）。
/// 未安装时网关放行本控制器（SetupGate 白名单），其余端点全部 423。
/// </summary>
[ApiController]
[Route("api/setup")]
public sealed class SetupController(
    SetupService setup, SetupProgressState progress,
    ModuleRuntimeHost runtime, ApplicationPartManager partManager) : ControllerBase
{
    /// <summary>当前首装状态。</summary>
    [HttpGet("status")]
    public IActionResult Status()
    {
        var state = setup.GetState();
        return Ok(new
        {
            state.Installed,
            state.Provider,
            state.CompletedAt
        });
    }

    /// <summary>测试数据库连接（真实连接，异常即失败）。</summary>
    [HttpPost("test-connection")]
    public async Task<IActionResult> TestConnection([FromBody] TestConnectionRequest req, CancellationToken ct)
    {
        if (setup.IsInstalled)
            return Conflict(new { ok = false, message = "系统已完成安装，禁止重复执行安装向导。" });

        if (!DbProviders.IsValid(req.Provider))
            return BadRequest(new { message = $"不支持的数据库 Provider：{req.Provider}" });

        try
        {
            await DbOptionsFactory.TestConnectionAsync(req.Provider, req.ConnectionString ?? "", ct);
            return Ok(new { ok = true, message = "连接成功" });
        }
        catch (Exception ex)
        {
            return BadRequest(new { ok = false, message = $"连接失败：{ex.Message}" });
        }
    }

    /// <summary>安装进度（轮询）：percent 0-100 + stage 文案。</summary>
    [HttpGet("progress")]
    public IActionResult Progress() => Ok(new
    {
        progress.Running,
        progress.Percent,
        progress.Stage,
        progress.Success,
        progress.Error
    });

    /// <summary>完成安装：持久化配置 → 建库种子 → 立即加载全部模块（不重启）。进度经 /progress 轮询。</summary>
    [HttpPost("complete")]
    public async Task<IActionResult> Complete([FromBody] CompleteRequest req, CancellationToken ct)
    {
        if (setup.IsInstalled)
            return Conflict(new { ok = false, message = "系统已完成安装，禁止重复执行安装向导。" });

        if (!DbProviders.IsValid(req.Provider))
            return BadRequest(new { message = $"不支持的数据库 Provider：{req.Provider}" });
        if (string.IsNullOrWhiteSpace(req.AdminEmail))
            return BadRequest(new { message = "管理员邮箱不能为空" });
        if (string.IsNullOrWhiteSpace(req.AdminPassword) || req.AdminPassword.Length < 6)
            return BadRequest(new { message = "管理员密码不能少于 6 位" });

        progress.Reset();
        progress.Running = true;
        try
        {
            progress.Report(10, "校验安装配置");

            progress.Report(25, "创建数据库并写入种子");
            var state = await setup.CompleteAsync(new SetupState
            {
                Provider = req.Provider.ToLowerInvariant(),
                ConnectionString = req.ConnectionString ?? "",
                AdminEmail = req.AdminEmail.Trim().ToLowerInvariant(),
                AdminPassword = req.AdminPassword
            }, ct);

            progress.Report(65, "加载并启动全部模块");
            // 运行期动态加载：hostServices=null + 宿主 provider → BB 式模块级容器，
            // 模块 IHostedService（种子等）随 StartLoadedModulesAsync 立即启动，无需重启宿主。
            runtime.LoadAll(null, partManager, HttpContext.RequestServices);
            await runtime.StartLoadedModulesAsync(HttpContext.RequestServices);

            progress.Report(100, "安装完成");
            progress.Success = true;
            return Ok(new { ok = true, state.Installed, state.Provider });
        }
        catch (InvalidOperationException ex)
        {
            progress.Error = ex.Message;
            return BadRequest(new { ok = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            progress.Error = ex.Message;
            return Problem(title: "安装失败", detail: ex.Message);
        }
        finally
        {
            progress.Running = false;
        }
    }

    public sealed record TestConnectionRequest(string Provider, string? ConnectionString);
    public sealed record CompleteRequest(string Provider, string? ConnectionString, string AdminEmail, string AdminPassword);
}

/// <summary>首装进度（内存态，安装 API 与进度轮询端点共享）。</summary>
public sealed class SetupProgressState
{
    public bool Running { get; set; }
    public int Percent { get; set; }
    public string Stage { get; set; } = "";
    public bool Success { get; set; }
    public string? Error { get; set; }

    public void Reset()
    {
        Running = false; Percent = 0; Stage = ""; Success = false; Error = null;
    }

    public void Report(int percent, string stage)
    {
        Percent = Math.Clamp(percent, 0, 100);
        Stage = stage;
    }
}
