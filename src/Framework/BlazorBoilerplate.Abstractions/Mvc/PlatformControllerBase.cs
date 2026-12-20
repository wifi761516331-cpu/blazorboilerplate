using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台统一 API 控制器基类：
/// 所有模块控制器继承本基类，统一输出 <see cref="ApiResult"/> / <see cref="ApiResult{T}"/> / <see cref="PagedResult{T}"/>，
/// 不再散落使用 NoContent() / 匿名对象 / 裸数组。
/// </summary>
public abstract class PlatformControllerBase : ControllerBase
{
    protected ActionResult<ApiResult> Success(string message = "") =>
        Ok(ApiResult.Ok(message));

    protected ActionResult<ApiResult<T>> Success<T>(T data, string message = "") =>
        Ok(ApiResult<T>.Ok(data, message));

    protected ActionResult<ApiResult<PagedResult<T>>> SuccessPage<T>(PagedResult<T> page, string message = "") =>
        Ok(ApiResult<PagedResult<T>>.Ok(page, message));

    protected ActionResult<ApiResult> Fail(string message, int statusCode = StatusCodes.Status400BadRequest) =>
        StatusCode(statusCode, ApiResult.Fail(message, statusCode, HttpContext?.TraceIdentifier));

    protected ActionResult<ApiResult<T>> Fail<T>(string message, int statusCode = StatusCodes.Status400BadRequest) =>
        StatusCode(statusCode, ApiResult<T>.Fail(message, statusCode, HttpContext?.TraceIdentifier));
}

