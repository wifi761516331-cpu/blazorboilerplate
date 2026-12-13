namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 当前请求用户抽象（纯 .NET 契约，解耦 Application/Persistence 与 HttpContext）。
/// 后台任务、定时作业、单元测试等非 HTTP 场景下 <see cref="IsAuthenticated"/> 为 false，各字段安全返回 null/空集合。
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    string? UserId { get; }
    string? UserName { get; }
    string? Email { get; }
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyCollection<string> Permissions { get; }
    bool HasPermission(string permission);
}

