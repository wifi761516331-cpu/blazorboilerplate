namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 通用授权抽象：使用方实现“当前调用者是谁、有什么权限、某请求是否允许”。
/// 核心不绑定 ASP.NET Core Authorization，也不定义 User/Role/Permission 业务实体。
/// </summary>
public interface IAuthorizationService
{
    Task AuthorizeAsync(object request, CancellationToken ct = default);
}
