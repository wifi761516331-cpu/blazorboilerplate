using Microsoft.EntityFrameworkCore;
using Platform.Files.Domain;

namespace Platform.Files.Application;

/// <summary>文件模块持久化抽象（依赖倒置：Application/Controllers 仅依赖此接口，不依赖 Infrastructure）。</summary>
public interface IFileDbContext
{
    DbSet<StoredFile> Files { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
