namespace Platform.Identity.Application;

/// <summary>
/// 用户头像文件存储抽象（Clean Architecture 依赖倒置：Application 仅依赖此接口，由 Infrastructure 实现本地持久化）。
/// </summary>
public interface IAvatarStorage
{
    /// <summary>保存头像图片（自动清理该用户旧头像），返回生成的文件名及访问 URL。</summary>
    Task<(string fileName, string avatarUrl)> SaveAsync(Guid userId, string ext, Stream content, CancellationToken ct = default);

    /// <summary>按文件名打开头像只读流与 Content-Type；路径非法、扩展名不受支持或文件不存在时返回 null。</summary>
    (Stream stream, string contentType)? OpenRead(string fileName);
}
