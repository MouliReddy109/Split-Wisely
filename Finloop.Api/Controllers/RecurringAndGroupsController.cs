using Asp.Versioning;
using Finloop.Api.Authorization;
using Finloop.Application.Common;
using Finloop.Application.DTOs;
using Finloop.Application.Interfaces;
using Finloop.Domain.Constants;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/recurring")]
public class RecurringController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    public RecurringController(AppDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    [HttpGet]
    [HasPermission(AppPermissions.RecurringManage)]
    public async Task<IActionResult> GetAll()
    {
        var uid = _currentUser.UserId!.Value;
        var items = await _db.RecurringPayments.Where(r => r.UserId == uid && r.IsActive).OrderBy(r => r.NextDueDate).ToListAsync();
        return Ok(ApiResponse<List<RecurringPayment>>.Ok(items));
    }

    [HttpPost]
    [HasPermission(AppPermissions.RecurringManage)]
    public async Task<IActionResult> Create(CreateRecurringRequest req)
    {
        var uid = _currentUser.UserId!.Value;
        var item = new RecurringPayment
        {
            UserId = uid, GroupId = req.GroupId, Title = req.Title.Trim(), Category = req.Category,
            AmountPaise = req.AmountPaise, Currency = req.Currency.ToUpperInvariant(), IsVariableAmount = req.IsVariableAmount,
            Frequency = req.Frequency.ToLowerInvariant(), NextDueDate = req.NextDueDate, TotalInstallments = req.TotalInstallments
        };
        _db.RecurringPayments.Add(item);
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<RecurringPayment>.Ok(item, "Recurring bill/EMI created"));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(AppPermissions.RecurringManage)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var uid = _currentUser.UserId!.Value;
        var item = await _db.RecurringPayments.FirstOrDefaultAsync(r => r.Id == id && r.UserId == uid);
        if (item == null) return NotFound(ApiResponse<object>.Fail("Recurring payment not found."));

        item.IsActive = false;
        item.IsDeleted = true;
        item.DeletedAt = DateTime.UtcNow;
        item.DeletedBy = uid;

        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { id }, "Recurring bill/EMI deleted"));
    }

    [HttpPost("{id:guid}/mark-paid")]
    [HasPermission(AppPermissions.RecurringManage)]
    public async Task<IActionResult> MarkPaid(Guid id, [FromBody] MarkPaidRequest? req)
    {
        var uid = _currentUser.UserId!.Value;
        var item = await _db.RecurringPayments.FirstOrDefaultAsync(r => r.Id == id && r.UserId == uid) ?? throw new NotFoundException("Recurring payment not found.");

        await using var tx = await _db.Database.BeginTransactionAsync();
        var paidAmount = req?.OverrideAmountPaise ?? item.AmountPaise;
        var expense = new Expense
        {
            GroupId = item.GroupId, PaidByUserId = uid, Title = item.Title, Category = item.Category,
            AmountPaise = paidAmount, Currency = item.Currency, ExpenseDate = req?.PaidDate ?? DateTime.UtcNow, Notes = "Paid via Bills & EMIs"
        };
        _db.Expenses.Add(expense);

        item.PaidInstallments += 1;
        item.NextDueDate = item.Frequency switch
        {
            "weekly" => item.NextDueDate.AddDays(7),
            "quarterly" => item.NextDueDate.AddMonths(3),
            "yearly" => item.NextDueDate.AddYears(1),
            _ => item.NextDueDate.AddMonths(1)
        };
        if (item.TotalInstallments.HasValue && item.PaidInstallments >= item.TotalInstallments.Value) item.IsActive = false;

        _db.ActivityLogs.Add(new ActivityLog
        {
            UserId = uid, GroupId = item.GroupId, ExpenseId = expense.Id, Action = "expense_added",
            Title = item.Title, Subtitle = "Recurring bill / EMI paid", AmountPaise = paidAmount, Currency = item.Currency
        });
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(ApiResponse<object>.Ok(new { recurring = item, expense }, "Marked as paid"));
    }
}

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/groups")]
public class GroupsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    public GroupsController(AppDbContext db, ICurrentUserService currentUser) { _db = db; _currentUser = currentUser; }

    [HttpGet]
    [HasPermission(AppPermissions.GroupsManage)]
    public async Task<IActionResult> GetMyGroups()
    {
        var uid = _currentUser.UserId!.Value;
        var groups = await _db.Groups
            .AsNoTracking()
            .Where(g => g.Members.Any(m => m.UserId == uid))
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new
            {
                g.Id,
                g.Name,
                g.Type,
                g.SettleUpDate,
                g.SimplifyDebts,
                g.IsLocked,
                g.CreatedAt,
                Members = g.Members
                    .OrderBy(m => m.JoinedAt)
                    .Select(m => new
                    {
                        m.GroupId,
                        m.UserId,
                        m.Role,
                        m.JoinedAt,
                        FullName = m.User != null ? (m.User.FullName ?? m.User.PhoneNumber ?? m.User.Email) : null,
                        Email = m.User != null ? m.User.Email : null,
                        Phone = m.User != null ? m.User.PhoneNumber : null
                    })
                    .ToList()
            })
            .ToListAsync();
        return Ok(ApiResponse<object>.Ok(groups));
    }

    [HttpPost]
    [HasPermission(AppPermissions.GroupsManage)]
    public async Task<IActionResult> Create(CreateGroupRequest req)
    {
        var uid = _currentUser.UserId!.Value;
        var memberIds = req.MemberIds.Append(uid).Distinct().ToList();
        var group = new Group
        {
            Name = req.Name.Trim(), Type = req.Type, SettleUpDate = req.SettleUpDate, SimplifyDebts = req.SimplifyDebts,
            Members = memberIds.Select(mId => new GroupMember { UserId = mId, Role = mId == uid ? "admin" : "member" }).ToList()
        };
        _db.Groups.Add(group);
        _db.ActivityLogs.Add(new ActivityLog { UserId = uid, GroupId = group.Id, Action = "group_created", Title = group.Name, Subtitle = $"Created group with {memberIds.Count} member(s)" });
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<Group>.Ok(group, "Group created"));
    }

    public record AddGroupMembersRequest(List<Guid> MemberIds);

    [HttpPost("{id:guid}/members")]
    [HasPermission(AppPermissions.GroupsManage)]
    public async Task<IActionResult> AddMembers(Guid id, AddGroupMembersRequest req)
    {
        var uid = _currentUser.UserId!.Value;
        var group = await _db.Groups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return NotFound(ApiResponse<Group>.Fail("Group not found."));
        if (!group.Members.Any(m => m.UserId == uid)) return Forbid();

        var existingIds = group.Members.Select(m => m.UserId).ToHashSet();
        var candidateIds = (req.MemberIds ?? new List<Guid>()).Distinct().Where(mid => !existingIds.Contains(mid)).ToList();

        if (candidateIds.Count > 0)
        {
            // Include both registered and invited placeholder users (!IsDeleted)
            var validUserIds = await _db.Users
                .Where(u => candidateIds.Contains(u.Id) && !u.IsDeleted)
                .Select(u => u.Id)
                .ToListAsync();

            foreach (var memberId in validUserIds)
            {
                group.Members.Add(new GroupMember { GroupId = group.Id, UserId = memberId, Role = "member" });
            }

            if (validUserIds.Count > 0)
            {
                _db.ActivityLogs.Add(new ActivityLog
                {
                    UserId = uid,
                    GroupId = group.Id,
                    Action = "member_added",
                    Title = group.Name,
                    Subtitle = $"Added {validUserIds.Count} member(s)"
                });
                await _db.SaveChangesAsync();
            }
        }

        return Ok(ApiResponse<Group>.Ok(group, "Members added"));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(AppPermissions.GroupsManage)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var uid = _currentUser.UserId!.Value;
        var group = await _db.Groups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return NotFound(ApiResponse<object>.Fail("Group not found."));
        if (!group.Members.Any(m => m.UserId == uid)) return Forbid();

        var hasActiveExpenses = await _db.Expenses.AnyAsync(e => e.GroupId == id && !e.IsDeleted);
        var hasActiveSettlements = await _db.Settlements.AnyAsync(s => s.GroupId == id && !s.IsDeleted);
        if (hasActiveExpenses || hasActiveSettlements)
            return BadRequest(ApiResponse<object>.Fail("Cannot delete a group with active expenses or settlements."));

        group.IsDeleted = true;
        group.DeletedAt = DateTime.UtcNow;
        group.DeletedBy = uid;

        _db.ActivityLogs.Add(new ActivityLog
        {
            UserId = uid,
            GroupId = group.Id,
            Action = "group_deleted",
            Title = $"Deleted group \"{group.Name}\"",
            Subtitle = "Group removed"
        });

        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { id }, "Group deleted"));
    }
}