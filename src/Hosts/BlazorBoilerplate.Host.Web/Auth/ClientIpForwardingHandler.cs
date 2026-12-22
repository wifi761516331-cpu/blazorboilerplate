using Microsoft.AspNetCore.Http;

namespace BlazorBoilerplate.Host.Web.Auth;

/// <summary>
/// 出站到 Host.Api 的客户端 IP 透传处理器：
/// 用 Web 宿主可信的 <c>HttpContext.Connection.RemoteIpAddress</c> 覆盖 <c>X-Forwarded-For</c>，
/// 让 API 的审计日志与限流按真实访问者 IP 记录，同时避免客户端伪造转发头。
/// 若 Web 宿主前置反向代理并启用 UseForwardedHeaders，RemoteIpAddress 已是真实客户端 IP。
/// </summary>
public sealed class ClientIpForwardingHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    private const string ForwardedForHeader = "X-Forwarded-For";

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var remote = accessor.HttpContext?.Connection.RemoteIpAddress;
        if (remote is not null)
        {
            var clientIp = remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4().ToString() : remote.ToString();
            request.Headers.Remove(ForwardedForHeader);
            request.Headers.TryAddWithoutValidation(ForwardedForHeader, clientIp);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
