namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>
/// 当前登录用户账号资料的共享状态：集中保存头像地址，供顶栏 / 设置页 / 个人中心等跨组件同步。
/// 任一处加载或上传头像后写入本服务，订阅 <see cref="Changed"/> 的组件即时刷新，
/// 避免各组件各自缓存 profile 导致「换了头像但顶栏还是旧的」。
/// </summary>
public sealed class AccountStateService
{
    /// <summary>未设置头像时的回退地址（根绝对路径：子路径页面下相对路径会被解析到错误位置）。</summary>
    public const string DefaultAvatarUrl = "/assets/avatar.svg";

    private string _avatarUrl = DefaultAvatarUrl;

    /// <summary>当前头像地址（相对或绝对 URL），始终非空。</summary>
    public string AvatarUrl => _avatarUrl;

    /// <summary>头像地址发生变化时触发。</summary>
    public event Action? Changed;

    /// <summary>
    /// 写入头像地址；与当前值相同则不触发通知，避免初始化时无谓重绘。
    /// 传入空值回退到默认头像。
    /// </summary>
    public void SetAvatarUrl(string? avatarUrl)
    {
        var next = string.IsNullOrWhiteSpace(avatarUrl) ? DefaultAvatarUrl : avatarUrl;
        if (string.Equals(next, _avatarUrl, StringComparison.Ordinal))
            return;

        _avatarUrl = next;
        Changed?.Invoke();
    }
}
