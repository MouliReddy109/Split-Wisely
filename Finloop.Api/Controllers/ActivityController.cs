using Asp.Versioning;
using Finloop.Api.Authorization;
using Finloop.Application.Common;
using Finloop.Application.Interfaces;
using Finloop.Domain.Constants;
using Finloop.Domain.Entities;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

public record CreateActivityLogRequest(
    string Action,
    string Title,
    string? Subtitle = null,
    long? AmountPaise = null,
    string? Currency = null,
    string? ExpenseId = null,
    string? GroupId = null,
    DateTime? CreatedAt = null
);

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class ActivityController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    public ActivityController(AppDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    [HttpGet]
    [HasPermission(AppPermissions.AuditRead)]
    public async Task<IActionResult> GetFeed([FromQuery] PagedQuery query)
    {
        var uid = _currentUser.UserId!.Value;
        var q = _db.ActivityLogs.Where(a => a.UserId == uid).OrderByDescending(a => a.CreatedAt);
        var total = await q.CountAsync();
        var items = await q.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync();
        return Ok(ApiResponse<PagedResult<ActivityLog>>.Ok(new PagedResult<ActivityLog> { Items = items, Page = query.Page, PageSize = query.PageSize, TotalCount = total }));
    }

    [HttpPost]
    [HasPermission(AppPermissions.ExpensesWrite)]
    public async Task<IActionResult> Create([FromBody] CreateActivityLogRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Action) || string.IsNullOrWhiteSpace(req.Title))
            return BadRequest(ApiResponse<ActivityLog>.Fail("Action and Title are required."));

        var uid = _currentUser.UserId!.Value;
        Guid? parsedExpenseId = Guid.TryParse(req.ExpenseId, out var eid) ? eid : null;
        Guid? parsedGroupId = Guid.TryParse(req.GroupId, out var gid) ? gid : null;

        var log = new ActivityLog
        {
            UserId = uid,
            Action = req.Action.Trim(),
            Title = req.Title.Trim(),
            Subtitle = req.Subtitle?.Trim(),
            AmountPaise = req.AmountPaise,
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "INR" : req.Currency.ToUpperInvariant(),
            ExpenseId = parsedExpenseId,
            GroupId = parsedGroupId,
            CreatedAt = req.CreatedAt?.ToUniversalTime() ?? DateTime.UtcNow
        };

        _db.ActivityLogs.Add(log);
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<ActivityLog>.Ok(log, "Activity logged"));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(AppPermissions.ExpensesWrite)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var uid = _currentUser.UserId!.Value;
        var log = await _db.ActivityLogs.FirstOrDefaultAsync(a => a.Id == id && a.UserId == uid);
        if (log == null)
            return NotFound(ApiResponse<object>.Fail("Activity log not found."));

        _db.ActivityLogs.Remove(log);
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { id }, "Activity removed"));
    }
}
