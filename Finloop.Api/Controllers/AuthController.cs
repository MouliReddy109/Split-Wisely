using Asp.Versioning;
using Finloop.Application.Common;
using Finloop.Application.DTOs;
using Finloop.Application.Interfaces;
using Finloop.Application.Mapping;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Finloop.Infrastructure.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IJwtTokenService _jwtService;
    private readonly IRefreshTokenService _refreshService;
    private readonly IOtpService _otpService;
    private readonly IEmailService _emailService;
    private readonly ICurrentUserService _currentUser;
    private readonly AppDbContext _db;
    private readonly IValidator<RegisterRequest> _registerValidator;

    public AuthController(
        UserManager<ApplicationUser> userManager, RoleManager<ApplicationRole> roleManager, SignInManager<ApplicationUser> signInManager,
        IJwtTokenService jwtService, IRefreshTokenService refreshService, IOtpService otpService,
        IEmailService emailService, ICurrentUserService currentUser, AppDbContext db,
        IValidator<RegisterRequest> registerValidator)
    {
        _userManager = userManager; _roleManager = roleManager; _signInManager = signInManager; _jwtService = jwtService;
        _refreshService = refreshService; _otpService = otpService; _emailService = emailService;
        _currentUser = currentUser; _db = db; _registerValidator = registerValidator;
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<AuthTokensDto>>> Register(RegisterRequest req)
    {
        var validation = await _registerValidator.ValidateAsync(req);
        if (!validation.IsValid)
            return BadRequest(ApiResponse<AuthTokensDto>.Fail("Validation failed", validation.ToDictionary()));

        var email = req.Email.Trim().ToLowerInvariant();
        var normalizedPhone = UsersController.NormalizePhoneE164(req.Phone);
        var last10 = UsersController.ExtractLast10Digits(normalizedPhone);

        var existingByEmail = await _userManager.FindByEmailAsync(email);
        if (existingByEmail != null && existingByEmail.IsRegistered)
        {
            // If an already-registered user opens an SMS/WhatsApp invite link, merge the invited placeholder into their existing account
            if (!string.IsNullOrWhiteSpace(req.InviteToken))
            {
                var tokenTrimmed = req.InviteToken.Trim();
                var invitedPlaceholder = await _db.Users.FirstOrDefaultAsync(u =>
                    !u.IsRegistered &&
                    u.InviteToken == tokenTrimmed &&
                    (u.InviteTokenExpiresAt == null || u.InviteTokenExpiresAt > DateTime.UtcNow));

                if (invitedPlaceholder != null && invitedPlaceholder.Id != existingByEmail.Id)
                {
                    if (string.IsNullOrWhiteSpace(existingByEmail.PhoneNumber) && !string.IsNullOrWhiteSpace(invitedPlaceholder.PhoneNumber))
                        existingByEmail.PhoneNumber = invitedPlaceholder.PhoneNumber;

                    var placeholderMemberships = await _db.GroupMembers.Where(gm => gm.UserId == invitedPlaceholder.Id).ToListAsync();
                    foreach (var gm in placeholderMemberships)
                    {
                        var alreadyMember = await _db.GroupMembers.AnyAsync(x => x.GroupId == gm.GroupId && x.UserId == existingByEmail.Id);
                        if (!alreadyMember)
                            _db.GroupMembers.Add(new GroupMember { GroupId = gm.GroupId, UserId = existingByEmail.Id, Role = gm.Role, JoinedAt = gm.JoinedAt });
                        _db.GroupMembers.Remove(gm);
                    }

                    var placeholderSplits = await _db.ExpenseSplits.Where(es => es.UserId == invitedPlaceholder.Id).ToListAsync();
                    foreach (var split in placeholderSplits)
                        split.UserId = existingByEmail.Id;

                    invitedPlaceholder.IsDeleted = true;
                    invitedPlaceholder.InviteToken = null;
                    invitedPlaceholder.InviteTokenExpiresAt = null;
                    await _db.SaveChangesAsync();
                    await _userManager.UpdateAsync(existingByEmail);

                    return Ok(ApiResponse<AuthTokensDto>.Ok(await BuildAuthResponseAsync(existingByEmail, "Invite Claim Merge"), "Invite linked to your existing account."));
                }
            }

            throw new ConflictException("An account with this email already exists.");
        }

        if (last10.Length == 10 && await _db.Users.AnyAsync(u => u.IsRegistered && u.PhoneNumber != null && u.PhoneNumber.EndsWith(last10)))
            throw new ConflictException("An account with this phone number already exists.");

        // Claim an existing invited placeholder account by InviteToken, email, or phone number
        ApplicationUser? placeholder = null;
        if (!string.IsNullOrWhiteSpace(req.InviteToken))
        {
            var tokenTrimmed = req.InviteToken.Trim();
            placeholder = await _db.Users.FirstOrDefaultAsync(u =>
                !u.IsRegistered &&
                u.InviteToken == tokenTrimmed &&
                (u.InviteTokenExpiresAt == null || u.InviteTokenExpiresAt > DateTime.UtcNow));
        }

        placeholder ??= existingByEmail is { IsRegistered: false } ? existingByEmail : null;

        if (placeholder == null && last10.Length == 10)
        {
            placeholder = await _db.Users.FirstOrDefaultAsync(u =>
                !u.IsRegistered && u.PhoneNumber != null && u.PhoneNumber.EndsWith(last10));
        }

        ApplicationUser user;
        if (placeholder != null)
        {
            user = placeholder;
            user.UserName = email;
            user.NormalizedUserName = email.ToUpperInvariant();
            user.Email = email;
            user.NormalizedEmail = email.ToUpperInvariant();
            user.FullName = req.FullName.Trim();
            user.DefaultCurrency = req.DefaultCurrency.ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(normalizedPhone)) user.PhoneNumber = normalizedPhone;
            user.IsActive = true;
            user.IsRegistered = true;
            user.InviteToken = null;
            user.InviteTokenExpiresAt = null;
            user.UpdatedAt = DateTime.UtcNow;

            var passResult = await _userManager.AddPasswordAsync(user, req.Password);
            if (!passResult.Succeeded)
                return BadRequest(ApiResponse<AuthTokensDto>.Fail(string.Join("; ", passResult.Errors.Select(e => e.Description))));

            await _userManager.UpdateAsync(user);
            await EnsureUserRoleAssignedAsync(user);
        }
        else
        {
            user = new ApplicationUser
            {
                UserName = email, Email = email, PhoneNumber = normalizedPhone,
                FullName = req.FullName.Trim(), DefaultCurrency = req.DefaultCurrency.ToUpperInvariant(),
                IsActive = true, IsRegistered = true
            };

            var result = await _userManager.CreateAsync(user, req.Password);
            if (!result.Succeeded)
                return BadRequest(ApiResponse<AuthTokensDto>.Fail(string.Join("; ", result.Errors.Select(e => e.Description))));

            await EnsureUserRoleAssignedAsync(user);
        }

        var otp = await _otpService.GenerateAsync(user.Id, "EmailVerification", TimeSpan.FromHours(2));
        var verificationLink = BuildEncryptedVerifyLink(email, otp);
        try
        {
            await _emailService.SendEmailVerificationAsync(email, user.FullName, otp, verificationLink);
        }
        catch
        {
            // Non-fatal if SMTP is unconfigured
        }

        return Ok(ApiResponse<AuthTokensDto>.Ok(await BuildAuthResponseAsync(user, "Initial Registration"), "Registration successful. Please verify your email."));
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<AuthTokensDto>>> Login(LoginRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _userManager.FindByEmailAsync(email);

        if (user == null || !user.IsActive || user.IsDeleted || !user.IsRegistered)
        {
            await LogAttemptAsync(email, user?.Id, false, "User not found or inactive");
            throw new UnauthorizedAppException("Invalid email or password.");
        }

        var check = await _signInManager.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            await LogAttemptAsync(email, user.Id, false, "Account locked out");
            throw new BusinessRuleException("Account temporarily locked due to multiple failed login attempts.", "ACCOUNT_LOCKED");
        }
        if (!check.Succeeded)
        {
            await LogAttemptAsync(email, user.Id, false, "Wrong password");
            throw new UnauthorizedAppException("Invalid email or password.");
        }

        await LogAttemptAsync(email, user.Id, true, null);
        return Ok(ApiResponse<AuthTokensDto>.Ok(await BuildAuthResponseAsync(user, req.DeviceInfo ?? _currentUser.UserAgent), "Login successful"));
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<AuthTokensDto>>> Refresh(RefreshTokenRequest req)
    {
        var (user, newRawRefresh, newEntity) = await _refreshService.RotateAsync(
            req.RefreshToken, req.DeviceInfo ?? _currentUser.UserAgent, _currentUser.IpAddress);
        var (accessToken, accessExp) = await _jwtService.GenerateAccessTokenAsync(user);
        return Ok(ApiResponse<AuthTokensDto>.Ok(
            new AuthTokensDto(accessToken, accessExp, newRawRefresh, newEntity.ExpiresAt, await BuildUserProfileAsync(user)), "Token rotated"));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<ActionResult<ApiResponse<object>>> Logout(LogoutRequest req)
    {
        await _refreshService.RevokeTokenAsync(req.RefreshToken, "User logout");
        return Ok(ApiResponse<object>.Ok(new { }, "Logged out"));
    }

    [Authorize]
    [HttpPost("logout-all")]
    public async Task<ActionResult<ApiResponse<object>>> LogoutAll()
    {
        var uid = _currentUser.UserId!.Value;
        var user = await _userManager.FindByIdAsync(uid.ToString()) ?? throw new NotFoundException("User not found");
        user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        await _refreshService.RevokeAllForUserAsync(uid, "Logout from all devices");
        return Ok(ApiResponse<object>.Ok(new { }, "Signed out from all devices"));
    }

    [HttpPost("verify-email")]
    public async Task<ActionResult<ApiResponse<object>>> VerifyEmail(VerifyEmailRequest req)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim().ToLowerInvariant()) ?? throw new BusinessRuleException("Invalid verification request.");
        var (valid, _) = await _otpService.VerifyAndConsumeAsync(user.Id, "EmailVerification", req.Code);
        if (!valid) throw new BusinessRuleException("Invalid or expired verification code.");
        user.EmailConfirmed = true;
        await _userManager.UpdateAsync(user);
        return Ok(ApiResponse<object>.Ok(new { }, "Email verified successfully."));
    }

    [HttpPost("resend-verification")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<object>>> ResendVerification(ResendVerificationRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _userManager.FindByEmailAsync(email);
        if (user != null && !user.EmailConfirmed && user.IsActive)
        {
            var otp = await _otpService.GenerateAsync(user.Id, "EmailVerification", TimeSpan.FromHours(2));
            var verificationLink = BuildEncryptedVerifyLink(email, otp);
            try
            {
                await _emailService.SendEmailVerificationAsync(email, user.FullName, otp, verificationLink);
            }
            catch (Exception)
            {
                return StatusCode(500, ApiResponse<object>.Fail("Failed to send verification email. Please try again later."));
            }
        }
        return Ok(ApiResponse<object>.Ok(new { }, "If an unverified account exists for that email, a verification link has been sent."));
    }

    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<object>>> ForgotPassword(ForgotPasswordRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _userManager.FindByEmailAsync(email);
        if (user != null && user.IsActive)
        {
            var otp = await _otpService.GenerateAsync(user.Id, "PasswordReset", TimeSpan.FromMinutes(2));
            try
            {
                await _emailService.SendForgotPasswordAsync(email, user.FullName, otp, string.Empty);
            }
            catch (Exception)
            {
                return StatusCode(500, ApiResponse<object>.Fail("Failed to send reset code email. Please try again later."));
            }
        }
        return Ok(ApiResponse<object>.Ok(new { }, "If an account exists for that email, a password reset code has been sent."));
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<object>>> ResetPassword(ResetPasswordRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _userManager.FindByEmailAsync(email) ?? throw new BusinessRuleException("Invalid reset code.");
        var (valid, _) = await _otpService.VerifyAndConsumeAsync(user.Id, "PasswordReset", req.Code);
        if (!valid) throw new BusinessRuleException("Invalid or expired reset code.");

        var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
        var res = await _userManager.ResetPasswordAsync(user, resetToken, req.NewPassword);
        if (!res.Succeeded)
            return BadRequest(ApiResponse<object>.Fail(string.Join("; ", res.Errors.Select(e => e.Description))));

        user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        await _refreshService.RevokeAllForUserAsync(user.Id, "Password reset");
        try { await _emailService.SendPasswordResetConfirmationAsync(email, user.FullName); } catch { }
        return Ok(ApiResponse<object>.Ok(new { }, "Password has been reset."));
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResponse<object>>> ChangePassword(ChangePasswordRequest req)
    {
        var user = await _userManager.FindByIdAsync(_currentUser.UserId!.Value.ToString()) ?? throw new NotFoundException("User not found.");
        var res = await _userManager.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
        if (!res.Succeeded)
            return BadRequest(ApiResponse<object>.Fail(string.Join("; ", res.Errors.Select(e => e.Description))));

        user.TokenVersion += 1;
        await _userManager.UpdateAsync(user);
        await _refreshService.RevokeAllForUserAsync(user.Id, "Password changed");
        try { await _emailService.SendPasswordChangedNotificationAsync(user.Email!, user.FullName); } catch { }
        return Ok(ApiResponse<object>.Ok(new { }, "Password changed. Please sign in again."));
    }

    [HttpPost("otp/verify")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<ApiResponse<object>>> VerifyOtp(VerifyOtpRequest req)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim().ToLowerInvariant()) ?? throw new BusinessRuleException("Invalid OTP request.");
        var (valid, _) = await _otpService.VerifyAndConsumeAsync(user.Id, req.Purpose, req.Code);
        if (!valid) throw new BusinessRuleException("Invalid or expired OTP.");
        return Ok(ApiResponse<object>.Ok(new { verified = true }, "OTP verified."));
    }

    private string BuildEncryptedVerifyLink(string email, string otp)
    {
        var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var secret = config["Jwt:Secret"] ?? Environment.GetEnvironmentVariable("JWT_SECRET") ?? "finloop-verify-fallback-key";
        var payload = System.Text.Json.JsonSerializer.Serialize(new { email, code = otp });
        var encryptedToken = CryptoHelper.EncryptToken(payload, secret);
        var baseUrl = Environment.GetEnvironmentVariable("APP_PUBLIC_URL")?.TrimEnd('/')
            ?? $"{Request.Scheme}://{Request.Host}";
        return $"{baseUrl}/verify?token={encryptedToken}";
    }

    private async Task<AuthTokensDto> BuildAuthResponseAsync(ApplicationUser user, string deviceInfo)
    {
        await EnsureDefaultEmailSettingsAsync(user.Id);
        var (accessToken, accessExp) = await _jwtService.GenerateAccessTokenAsync(user);
        var (rawRefresh, refreshEntity) = await _refreshService.IssueAsync(user, deviceInfo, _currentUser.IpAddress);
        return new AuthTokensDto(accessToken, accessExp, rawRefresh, refreshEntity.ExpiresAt, await BuildUserProfileAsync(user));
    }

    private async Task EnsureDefaultEmailSettingsAsync(Guid userId)
    {
        if (!await _db.UserEmailSettings.AnyAsync(s => s.UserId == userId))
        {
            _db.UserEmailSettings.Add(new UserEmailSettings { UserId = userId });
            await _db.SaveChangesAsync();
        }
    }

    private async Task<UserProfileDto> BuildUserProfileAsync(ApplicationUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var perms = await _db.RolePermissions.Where(rp => roles.Contains(rp.Role.Name!)).Select(rp => rp.Permission.Code).Distinct().ToListAsync();
        return user.ToUserProfile(roles, perms);
    }

    private async Task LogAttemptAsync(string email, Guid? userId, bool succeeded, string? reason)
    {
        _db.LoginAttemptLogs.Add(new LoginAttemptLog { Email = email, UserId = userId, Succeeded = succeeded, FailureReason = reason, IpAddress = _currentUser.IpAddress, UserAgent = _currentUser.UserAgent });
        await _db.SaveChangesAsync();
    }

    private async Task EnsureUserRoleAssignedAsync(ApplicationUser user)
    {
        if (!await _roleManager.RoleExistsAsync("User"))
        {
            await _roleManager.CreateAsync(new ApplicationRole { Name = "User", Description = "Standard App User" });
        }

        var userRole = await _roleManager.FindByNameAsync("User");
        if (userRole != null)
        {
            var userPermCodes = new[]
            {
                Finloop.Domain.Constants.AppPermissions.ExpensesRead,
                Finloop.Domain.Constants.AppPermissions.ExpensesWrite,
                Finloop.Domain.Constants.AppPermissions.RecurringManage,
                Finloop.Domain.Constants.AppPermissions.GroupsManage,
                Finloop.Domain.Constants.AppPermissions.AuditRead
            };

            foreach (var code in userPermCodes)
            {
                var perm = await _db.Permissions.FirstOrDefaultAsync(p => p.Code == code);
                if (perm == null)
                {
                    perm = new Finloop.Domain.Entities.Permission { Code = code, Module = code.Split('.')[0], Description = code };
                    _db.Permissions.Add(perm);
                    await _db.SaveChangesAsync();
                }
                if (!await _db.RolePermissions.AnyAsync(rp => rp.RoleId == userRole.Id && rp.PermissionId == perm.Id))
                {
                    _db.RolePermissions.Add(new Finloop.Domain.Entities.RolePermission { RoleId = userRole.Id, PermissionId = perm.Id });
                }
            }
            await _db.SaveChangesAsync();
        }

        if (!await _userManager.IsInRoleAsync(user, "User"))
        {
            await _userManager.AddToRoleAsync(user, "User");
        }
    }
}
