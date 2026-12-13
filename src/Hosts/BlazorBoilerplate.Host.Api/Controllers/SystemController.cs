using Microsoft.AspNetCore.Mvc;

namespace BlazorBoilerplate.Host.Api.Controllers;

/// <summary>系统级信息与健康检查。</summary>
[ApiController]
[Route("api/system")]
public sealed class SystemController : ControllerBase
{
    private readonly BlazorBoilerplate.ModuleRuntime.ModuleRuntimeHost _runtime;

    public SystemController(BlazorBoilerplate.ModuleRuntime.ModuleRuntimeHost runtime)
    {
        _runtime = runtime;
    }

    /// <summary>健康检查。</summary>
    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", time = DateTimeOffset.UtcNow });

    /// <summary>平台信息（版本、已加载模块数）。</summary>
    [HttpGet("info")]
    public IActionResult Info() => Ok(new
    {
        platform = "轻搭平台",
        contractVersion = BlazorBoilerplate.Abstractions.PlatformContract.CurrentVersion,
        dotnet = Environment.Version.ToString(),
        moduleCount = _runtime.Loaded.Count
    });
}
