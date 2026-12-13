using System.Collections.Concurrent;
using System.Net.Http.Json;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Auth;

/// <summary>
/// BFF 单飞无感刷新服务（Server 与 WASM 双模式共享）：
/// - AccessToken 有效期 2 分钟，剩余 &lt; 30 秒时提前无感换发新双令牌；
/// - 按用户邮箱加 SemaphoreSlim 锁 + 内存最新令牌快照，防止 2 分钟到期瞬间并发请求触发多次重复 refresh。
/// </summary>
public sealed class BffTokenRefreshService(IHttpClientFactory factory, ILogger<BffTokenRefreshService> logger)
{
    /// <summary>提前刷新窗口（秒）：距离过期不足 30 秒即触发无感刷新。</summary>
    public const int RefreshBeforeExpirySeconds = 30;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, WebAuth.LoginResponse> _latestByEmail = new(StringComparer.OrdinalIgnoreCase);

    public static bool NeedsRefresh(string? accessToken, long? expiresAtUnix = null)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            return true;

        var exp = expiresAtUnix ?? JwtTokenService.ReadExpirationUnix(accessToken);
        if (exp is null)
            return false;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return exp.Value - now <= RefreshBeforeExpirySeconds;
    }

    /// <summary>
    /// 确保拿到有效 AccessToken：若当前令牌未临近过期直接返回；
    /// 否则按用户单飞加锁刷新（若已有并发请求刚刷新出有效新令牌则直接复用）。
    /// 返回 (AccessToken, RefreshedResponse?)，RefreshedResponse 非空表示发生了刷新（调用方应回写 Cookie）。
    /// </summary>
    public async Task<(string? AccessToken, WebAuth.LoginResponse? Refreshed)> EnsureValidTokenAsync(
        string? email,
        string? currentAccessToken,
        string? currentRefreshToken,
        long? currentExpiresAt,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        // 先检查内存快照：并发请求可能刚为同一用户刷新出更新的令牌
        if (!forceRefresh && !string.IsNullOrWhiteSpace(email) &&
            _latestByEmail.TryGetValue(email, out var cached) &&
            !NeedsRefresh(cached.Token, cached.ExpiresAt))
        {
            var rotated = !string.Equals(cached.Token, currentAccessToken, StringComparison.Ordinal);
            return (cached.Token, rotated ? cached : null);
        }

        if (!forceRefresh && !NeedsRefresh(currentAccessToken, currentExpiresAt))
            return (currentAccessToken, null);

        if (string.IsNullOrWhiteSpace(currentRefreshToken))
            return (currentAccessToken, null);

        var lockKey = string.IsNullOrWhiteSpace(email) ? currentRefreshToken : email;
        var gate = _locks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // 双重检查：等待锁期间可能已被前一个请求刷新
            if (!forceRefresh && !string.IsNullOrWhiteSpace(email) &&
                _latestByEmail.TryGetValue(email, out var fresh) &&
                !NeedsRefresh(fresh.Token, fresh.ExpiresAt))
            {
                var rotated = !string.Equals(fresh.Token, currentAccessToken, StringComparison.Ordinal);
                return (fresh.Token, rotated ? fresh : null);
            }

            // 优先使用内存中最新滚动过的 RefreshToken
            var refreshToUse = !string.IsNullOrWhiteSpace(email) &&
                               _latestByEmail.TryGetValue(email, out var prev) &&
                               !string.IsNullOrWhiteSpace(prev.RefreshToken)
                ? prev.RefreshToken
                : currentRefreshToken;

            var client = factory.CreateClient("bff-auth");
            var apiResp = await client.PostApiAsync<WebAuth.LoginResponse>("api/auth/refresh", new { refreshToken = refreshToUse }, ct);
            if (!apiResp.Success || apiResp.Data is null || string.IsNullOrWhiteSpace(apiResp.Data.Token))
            {
                if (!string.IsNullOrWhiteSpace(email))
                    _latestByEmail.TryRemove(email, out _);
                logger.LogWarning("无感刷新令牌失败（HTTP {Status}）：{Email}", apiResp.Code, email);
                return (null, null);
            }

            var refreshed = apiResp.Data;

            if (!string.IsNullOrWhiteSpace(refreshed.Email))
                _latestByEmail[refreshed.Email] = refreshed;

            logger.LogDebug("已为用户 {Email} 无感刷新 AccessToken（新过期时间：{Exp}）", refreshed.Email, refreshed.ExpiresAt);
            return (refreshed.Token, refreshed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "无感刷新令牌异常：{Email}", email);
            return (currentAccessToken, null);
        }
        finally
        {
            gate.Release();
        }
    }

    public void ClearUser(string? email)
    {
        if (!string.IsNullOrWhiteSpace(email))
            _latestByEmail.TryRemove(email, out _);
    }
}

