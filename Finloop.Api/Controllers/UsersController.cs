using Asp.Versioning;
using Finloop.Api.Authorization;
using Finloop.Application.Common;
using Finloop.Application.DTOs;
using Finloop.Application.Interfaces;
using Finloop.Application.Mapping;
using Finloop.Domain.Constants;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class UsersController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ICurrentUserService _currentUser;
    private readonly IRefreshTokenService _refreshService;
    private readonly IOtpService _otpService;
    private readonly IEmailService _emailService;
    private readonly AppDbContext _db;

    public UsersController(
        UserManager<ApplicationUser> userManager, ICurrentUserService currentUser,
        IRefreshTokenService refreshService, IOtpService otpService, IEmailService emailService, AppDbContext db)
    {
        _userManager = userManager; _currentUser = currentUser; _refreshService = refreshService;
        _otpService = otpService; _emailService = emailService; _db = db;
    }

    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<UserProfileDto>>> GetMe()
    {
        var user = await _userManager.FindByIdAsync(_currentUser.UserId!.Value.ToString()) ?? throw new NotFoundException("User not found.");
        return Ok(ApiResponse<UserProfileDto>.Ok(await MapProfileAsync(user)));
    }

    [HttpPut("me")]
    public async Task<ActionResult<ApiResponse<UserProfileDto>>> UpdateMe(UpdateProfileRequest req)
    {
        var user = await _userManager.FindByIdAsync(_currentUser.UserId!.Value.ToString()) ?? throw new NotFoundException("User not found.");
        user.FullName = req.FullName.Trim();
        user.DefaultCurrency = req.DefaultCurrency.ToUpperInvariant();
        user.AvatarUrl = req.AvatarUrl;
        user.UpdatedAt = DateTime.UtcNow;
        user.UpdatedBy = user.Id;
        await _userManager.UpdateAsync(user);
        return Ok(ApiResponse<UserProfileDto>.Ok(await MapProfileAsync(user), "Profile updated"));
    }

    [HttpPost("me/change-email/request")]
    public async Task<ActionResult<ApiResponse<object>>> RequestEmailChange(RequestEmailChangeDto req)
    {
        var user = await _userManager.FindByIdAsync(_currentUser.UserId!.Value.ToString()) ?? throw new NotFoundException("User not found.");
        if (!await _userManager.CheckPasswordAsync(user, req.CurrentPassword)) throw new UnauthorizedAppException("Current password is incorrect.");
        var newEmail = req.NewEmail.Trim().ToLowerInvariant();
        if (await _userManager.FindByEmailAsync(newEmail) != null) throw new ConflictException("Email address is already in use.");

        var otp = await _otpService.GenerateAsync(user.Id, "EmailChange", TimeSpan.FromMinutes(15), newEmail);
        await _emailService.SendEmailVerificationAsync(newEmail, user.FullName, otp, $"https://finloop.app/confirm-email?code={otp}");
        return Ok(ApiResponse<object>.Ok(new { }, "Verification code sent to your new email address."));
    }

    [HttpPost("me/change-email/confirm")]
    public async Task<ActionResult<ApiResponse<UserProfileDto>>> ConfirmEmailChange(ConfirmEmailChangeDto req)
    {
        var user = await _userManager.FindByIdAsync(_currentUser.UserId!.Value.ToString()) ?? throw new NotFoundException("User not found.");
        var (valid, newEmail) = await _otpService.VerifyAndConsumeAsync(user.Id, "EmailChange", req.Code);
        if (!valid || string.IsNullOrWhiteSpace(newEmail)) throw new BusinessRuleException("Invalid or expired email change code.");

        user.Email = newEmail; user.NormalizedEmail = newEmail.ToUpperInvariant();
        user.UserName = newEmail; user.NormalizedUserName = newEmail.ToUpperInvariant();
        user.EmailConfirmed = true; user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        await _refreshService.RevokeAllForUserAsync(user.Id, "Email changed");
        return Ok(ApiResponse<UserProfileDto>.Ok(await MapProfileAsync(user), "Email address updated."));
    }

    [HttpGet("me/sessions")]
    public async Task<ActionResult<ApiResponse<List<SessionDto>>>> GetSessions()
    {
        var uid = _currentUser.UserId!.Value;
        var sessions = await _db.RefreshTokens.Where(r => r.UserId == uid).OrderByDescending(r => r.CreatedAt).Take(20)
            .Select(r => new SessionDto(r.Id, r.DeviceInfo, r.IpAddress, r.CreatedAt, r.ExpiresAt, r.RevokedAt == null && r.ExpiresAt > DateTime.UtcNow)).ToListAsync();
        return Ok(ApiResponse<List<SessionDto>>.Ok(sessions));
    }

    [HttpDelete("me/sessions/{sessionId:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> RevokeSession(Guid sessionId)
    {
        var uid = _currentUser.UserId!.Value;
        var session = await _db.RefreshTokens.FirstOrDefaultAsync(r => r.Id == sessionId && r.UserId == uid) ?? throw new NotFoundException("Session not found.");
        session.RevokedAt = DateTime.UtcNow; session.RevokedReason = "Revoked by user";
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { }, "Session revoked."));
    }

    [HttpGet]
    [HasPermission(AppPermissions.UsersRead)]
    public async Task<ActionResult<ApiResponse<PagedResult<UserProfileDto>>>> GetAll([FromQuery] PagedQuery query, [FromQuery] bool? isActive)
    {
        var q = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(u => u.FullName.ToLower().Contains(term) || u.Email!.ToLower().Contains(term));
        }
        if (isActive.HasValue) q = q.Where(u => u.IsActive == isActive.Value);
        q = query.SortBy?.ToLowerInvariant() switch
        {
            "name" => query.SortDesc ? q.OrderByDescending(u => u.FullName) : q.OrderBy(u => u.FullName),
            "email" => query.SortDesc ? q.OrderByDescending(u => u.Email) : q.OrderBy(u => u.Email),
            _ => query.SortDesc ? q.OrderByDescending(u => u.CreatedAt) : q.OrderBy(u => u.CreatedAt)
        };
        var total = await q.CountAsync();
        var users = await q.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync();
        var dtos = new List<UserProfileDto>();
        foreach (var u in users) dtos.Add(await MapProfileAsync(u));
        return Ok(ApiResponse<PagedResult<UserProfileDto>>.Ok(new PagedResult<UserProfileDto> { Items = dtos, Page = query.Page, PageSize = query.PageSize, TotalCount = total }));
    }

    [HttpGet("{id:guid}")]
    [HasPermission(AppPermissions.UsersRead)]
    public async Task<ActionResult<ApiResponse<UserProfileDto>>> GetById(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User not found.");
        return Ok(ApiResponse<UserProfileDto>.Ok(await MapProfileAsync(user)));
    }

    [HttpPatch("{id:guid}/status")]
    [HasPermission(AppPermissions.UsersManage)]
    public async Task<ActionResult<ApiResponse<object>>> SetActiveStatus(Guid id, [FromQuery] bool active)
    {
        var user = await _userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User not found.");
        user.IsActive = active; user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        if (!active) await _refreshService.RevokeAllForUserAsync(id, "Account deactivated");
        return Ok(ApiResponse<object>.Ok(new { user.Id, user.IsActive }, active ? "User activated" : "User deactivated"));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(AppPermissions.UsersManage)]
    public async Task<ActionResult<ApiResponse<object>>> SoftDelete(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User not found.");
        user.IsDeleted = true; user.IsActive = false; user.DeletedAt = DateTime.UtcNow; user.DeletedBy = _currentUser.UserId; user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        await _refreshService.RevokeAllForUserAsync(id, "User soft-deleted");
        return Ok(ApiResponse<object>.Ok(new { }, "User deleted"));
    }

    private async Task<UserProfileDto> MapProfileAsync(ApplicationUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var perms = await _db.RolePermissions.Where(rp => roles.Contains(rp.Role.Name!)).Select(rp => rp.Permission.Code).Distinct().ToListAsync();
        return user.ToUserProfile(roles, perms);
    }
}