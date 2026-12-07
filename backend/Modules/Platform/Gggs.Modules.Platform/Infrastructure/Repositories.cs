using Gggs.Data;
using Gggs.Modules.Platform.Application.Audit;
using Gggs.Modules.Platform.Domain.Audit;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Platform.Infrastructure;

public sealed class AuditLogRepository(AppDbContext dbContext) : IAuditLogRepository
{
    public async Task<bool> ExistsAsync(Guid auditLogId, CancellationToken cancellationToken = default)
        => await dbContext.AuditLogs.AnyAsync(log => log.Id == auditLogId, cancellationToken);

    public void Add(AuditLog auditLog) => dbContext.AuditLogs.Add(auditLog);
}
