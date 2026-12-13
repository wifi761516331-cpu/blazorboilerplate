using Microsoft.EntityFrameworkCore;
using Platform.Auditing.Domain;

namespace Platform.Auditing.Application;

/// <summary>审计模块持久化抽象（依赖倒置：Application/Controllers 仅依赖此接口，不依赖 Infrastructure）。</summary>
public interface IAuditDbContext
{
    DbSet<AuditLog> AuditLogs { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
