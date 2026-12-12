using Asp.Versioning;
using Finloop.Api.Authorization;
using Finloop.Application.Common;
using Finloop.Application.DTOs;
using Finloop.Application.Interfaces;
using Finloop.Domain.Constants;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class ExpensesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IValidator<CreateExpenseRequest> _validator;

    public ExpensesController(AppDbContext db, ICurrentUserService currentUser, IValidator<CreateExpenseRequest> validator)
    {
        _db = db; _currentUser = currentUser; _validator = validator;
    }

    [HttpGet]
    [HasPermission(AppPermissions.ExpensesRead)]
    public async Task<ActionResult<ApiResponse<PagedResult<Expense>>>> GetAll(
        [FromQuery] PagedQuery query, [FromQuery] Guid? groupId, [FromQuery] int? year, [FromQuery] int? month, [FromQuery] string? category)
    {
        var uid = _currentUser.UserId!.Value;
        var q = _db.Expenses.Include(e => e.Splits).AsNoTracking()
            .Where(e => e.CreatedBy == uid || e.PaidByUserId == uid || e.Splits.Any(s => s.UserId == uid));

        if (groupId.HasValue) q = q.Where(e => e.GroupId == groupId.Value);
        if (year.HasValue) q = q.Where(e => e.ExpenseDate.Year == year.Value);
        if (month.HasValue) q = q.Where(e => e.ExpenseDate.Month == month.Value);
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(e => e.Category == category);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(e => e.Title.ToLower().Contains(term) || (e.Notes != null && e.Notes.ToLower().Contains(term)));
        }

        q = query.SortBy?.ToLowerInvariant() switch
        {
            "amount" => query.SortDesc ? q.OrderByDescending(e => e.AmountPaise) : q.OrderBy(e => e.AmountPaise),
            _ => query.SortDesc ? q.OrderByDescending(e => e.ExpenseDate) : q.OrderBy(e => e.ExpenseDate)
        };

        var total = await q.CountAsync();
        var items = await q.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync();
        return Ok(ApiResponse<PagedResult<Expense>>.Ok(new PagedResult<Expense> { Items = items, Page = query.Page, PageSize = query.PageSize, TotalCount = total }));
    }

    [HttpPost]
    [HasPermission(AppPermissions.ExpensesWrite)]
    public async Task<ActionResult<ApiResponse<Expense>>> Create(CreateExpenseRequest req)
    {
        var validation = await _validator.ValidateAsync(req);
        if (!validation.IsValid) return BadRequest(ApiResponse<Expense>.Fail("Validation failed", validation.ToDictionary()));

        var uid = _currentUser.UserId!.Value;
        if (req.GroupId.HasValue)
        {
            var group = await _db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == req.GroupId.Value && !g.IsDeleted);
            if (group != null && group.IsLocked && group.CreatedBy != uid)
                return StatusCode(403, ApiResponse<Expense>.Fail("This group is locked. Only the group creator can add or edit expenses."));
        }
        var idemKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(idemKey))
        {
            var existingRecord = await _db.IdempotencyRecords.FirstOrDefaultAsync(i => i.UserId == uid && i.IdempotencyKey == idemKey && i.ExpiresAt > DateTime.UtcNow);
            if (existingRecord != null) return StatusCode(existingRecord.StatusCode, existingRecord.ResponseBody);
        }
       var expense = new Expense
        {
            GroupId = req.GroupId,
            PaidByUserId = req.PaidByUserId == Guid.Empty ? uid : req.PaidByUserId,
            Title = req.Title.Trim(),
            Category = req.Category,
            AmountPaise = req.AmountPaise,
            Currency = req.Currency.ToUpperInvariant(),
            ExpenseDate = req.ExpenseDate,
            Notes = req.Notes,
            ReceiptUris = req.ReceiptUris ?? new List<string>(),
            Splits = (req.Splits ?? new List<ExpenseSplitDto>()).Select(s => new ExpenseSplit { UserId = s.UserId, OwedPaise = s.OwedPaise, PaidPaise = s.PaidPaise }).ToList()
        };

        _db.Expenses.Add(expense);
        await _db.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(idemKey))
        {
            _db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                IdempotencyKey = idemKey, UserId = uid, RequestPath = Request.Path, StatusCode = 200,
                ResponseBody = System.Text.Json.JsonSerializer.Serialize(ApiResponse<Expense>.Ok(expense, "Expense created"), new System.Text.Json.JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }),
                ExpiresAt = DateTime.UtcNow.AddHours(24)
            });
            await _db.SaveChangesAsync();
        }
        return Ok(ApiResponse<Expense>.Ok(expense, "Expense created"));
    }
    [HttpPut("{id:guid}")]
    [HasPermission(AppPermissions.ExpensesWrite)]
    public async Task<ActionResult<ApiResponse<Expense>>> Update(Guid id, CreateExpenseRequest req)
    {
        var validation = await _validator.ValidateAsync(req);
        if (!validation.IsValid) return BadRequest(ApiResponse<Expense>.Fail("Validation failed", validation.ToDictionary()));

        var uid = _currentUser.UserId!.Value;
        if (req.GroupId.HasValue)
        {
            var group = await _db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == req.GroupId.Value && !g.IsDeleted);
            if (group != null && group.IsLocked && group.CreatedBy != uid)
                return StatusCode(403, ApiResponse<Expense>.Fail("This group is locked. Only the group creator can add or edit expenses."));
        }
        var expense = await _db.Expenses
            .Include(e => e.Splits)
            .FirstOrDefaultAsync(e => e.Id == id && (e.CreatedBy == uid || e.PaidByUserId == uid))
            ?? throw new NotFoundException("Expense not found.");

        expense.GroupId = req.GroupId;
        expense.PaidByUserId = req.PaidByUserId == Guid.Empty ? uid : req.PaidByUserId;
        expense.Title = req.Title.Trim();
        expense.Category = req.Category;
        expense.AmountPaise = req.AmountPaise;
        expense.Currency = req.Currency.ToUpperInvariant();
        expense.ExpenseDate = req.ExpenseDate;
        expense.Notes = req.Notes;
        if (req.ReceiptUris != null) expense.ReceiptUris = req.ReceiptUris;

        _db.ExpenseSplits.RemoveRange(expense.Splits);
        expense.Splits = (req.Splits ?? new List<ExpenseSplitDto>())
            .Select(s => new ExpenseSplit
            {
                ExpenseId = expense.Id,
                UserId = s.UserId,
                OwedPaise = s.OwedPaise,
                PaidPaise = s.PaidPaise
            })
            .ToList();

        await _db.SaveChangesAsync();
        return Ok(ApiResponse<Expense>.Ok(expense, "Expense updated"));
    }


    [HttpDelete("{id:guid}")]
    [HasPermission(AppPermissions.ExpensesWrite)]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid id)
    {
        var uid = _currentUser.UserId!.Value;
        var expense = await _db.Expenses.FirstOrDefaultAsync(e => e.Id == id && e.CreatedBy == uid) ?? throw new NotFoundException("Expense not found.");
        _db.Expenses.Remove(expense);
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { }, "Expense deleted"));
    }
}


