namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 业务规则拒绝：请求语法合法但违反领域约束（如「初始管理员不可禁用」「角色名已存在」）。
/// 由命令处理器抛出，宿主中间件统一映射为 409 Conflict + JSON 消息，
/// 而不是裸 500 —— 500 只留给真正的程序故障。
/// </summary>
public sealed class DomainRuleException(string message) : Exception(message);
