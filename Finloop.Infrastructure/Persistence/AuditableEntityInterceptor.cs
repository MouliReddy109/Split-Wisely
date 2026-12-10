using Finloop.Application.Interfaces;
using Finloop.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace Finloop.Infrastructure.Persistence;

public class AuditableEntityInterceptor : SaveChangesInterceptor
{
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeService _dateTime;
    public AuditableEntityInterceptor(ICurrentUserService currentUser, IDateTimeService dateTime) { _currentUser = currentUser; _dateTime = dateTime; }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) { ApplyAudit(eventData.Context); return base.SavingChanges(eventData, result); }
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) { ApplyAudit(eventData.Context); return base.SavingChangesAsync(eventData, result, ct); }

    private void ApplyAudit(DbContext? context)
    {
        if (context == null) return;
        var now = _dateTime.UtcNow;
        var userId = _currentUser.UserId;
        foreach (var entry in context.ChangeTracker.Entries<BaseAuditableEntity>())
        {
            if (entry.State == EntityState.Added) { entry.Entity.CreatedAt = now; entry.Entity.CreatedBy ??= userId; }
            else if (entry.State == EntityState.Modified) { entry.Entity.UpdatedAt = now; entry.Entity.UpdatedBy = userId; }
            else if (entry.State == EntityState.Deleted) { entry.State = EntityState.Modified; entry.Entity.IsDeleted = true; entry.Entity.DeletedAt = now; entry.Entity.DeletedBy = userId; }
        }
    }
}