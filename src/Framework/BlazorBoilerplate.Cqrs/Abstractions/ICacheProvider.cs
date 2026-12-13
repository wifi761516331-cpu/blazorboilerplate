namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 缓存能力抽象：由使用方提供具体缓存实现；核心项目不引用任何具体缓存库。
/// </summary>
public interface ICacheProvider
{
    Task<T> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? expiration,
        CancellationToken ct = default);

    Task RemoveAsync(string key, CancellationToken ct = default);

    Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default);
}
