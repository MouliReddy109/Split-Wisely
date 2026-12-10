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
}