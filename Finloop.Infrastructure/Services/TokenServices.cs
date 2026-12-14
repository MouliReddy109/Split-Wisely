using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Finloop.Application.Interfaces;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Finloop.Infrastructure.Services;

public class DateTimeService : IDateTimeService
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public static class CryptoHelper
{
    public static string Sha256(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    public static string GenerateSecureToken(int byteCount = 48) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(byteCount));

    public static string EncryptToken(string plainText, string secret)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);
        var combined = new byte[12 + 16 + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(cipherBytes, 0, combined, 28, cipherBytes.Length);
        return Convert.ToBase64String(combined).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static string? TryDecryptToken(string? token, string secret)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            var padded = token.Trim().Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }
            var combined = Convert.FromBase64String(padded);
            if (combined.Length < 29) return null;
            var key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
            var nonce = combined.AsSpan(0, 12);
            var tag = combined.AsSpan(12, 16);
            var cipherBytes = combined.AsSpan(28);
            var plainBytes = new byte[cipherBytes.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return null;
        }
    }
}

public class JwtTokenService : IJwtTokenService
{
    private readonly IConfiguration _config;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;

    public JwtTokenService(IConfiguration config, UserManager<ApplicationUser> userManager, AppDbContext db)
    {
        _config = config;
        _userManager = userManager;
        _db = db;
    }

    public async Task<(string AccessToken, DateTime ExpiresAt)> GenerateAccessTokenAsync(ApplicationUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var permissionCodes = await _db.RolePermissions
            .Where(rp => roles.Contains(rp.Role.Name!))
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToListAsync();

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new("name", user.FullName),
            new("tv", user.TokenVersion.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(permissionCodes.Select(p => new Claim("permission", p)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var minutes = int.TryParse(_config["Jwt:AccessTokenMinutes"], out var m) ? m : 20;
        var expires = DateTime.UtcNow.AddMinutes(minutes);

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: expires,
            signingCredentials: creds
        );

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public class RefreshTokenService : IRefreshTokenService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly ILogger<RefreshTokenService> _logger;

    public RefreshTokenService(AppDbContext db, IConfiguration config, ILogger<RefreshTokenService> logger)
    {
        _db = db;
        _config = config;
        _logger = logger;
    }

    public async Task<(string RawToken, RefreshToken Entity)> IssueAsync(
        ApplicationUser user, string deviceInfo, string ipAddress, string? familyId = null)
    {
        var raw = CryptoHelper.GenerateSecureToken();
        var days = int.TryParse(_config["Jwt:RefreshTokenDays"], out var d) ? d : 30;

        var entity = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = CryptoHelper.Sha256(raw),
            FamilyId = familyId ?? Guid.NewGuid().ToString("N"),
            DeviceInfo = deviceInfo,
            IpAddress = ipAddress,
            ExpiresAt = DateTime.UtcNow.AddDays(days)
        };

        _db.RefreshTokens.Add(entity);
        await _db.SaveChangesAsync();
        return (raw, entity);
    }

    public async Task<(ApplicationUser User, string NewRawToken, RefreshToken NewEntity)> RotateAsync(
        string rawRefreshToken, string deviceInfo, string ipAddress)
    {
        var hash = CryptoHelper.Sha256(rawRefreshToken);
        var existing = await _db.RefreshTokens.Include(r => r.User).FirstOrDefaultAsync(r => r.TokenHash == hash)
                       ?? throw new UnauthorizedAppException("Invalid refresh token.");

        if (existing.RevokedAt != null)
        {
            _logger.LogWarning("Refresh token reuse detected for User {UserId}, Family {FamilyId}", existing.UserId, existing.FamilyId);
            var familyTokens = await _db.RefreshTokens
                .Where(r => r.UserId == existing.UserId && r.FamilyId == existing.FamilyId && r.RevokedAt == null)
                .ToListAsync();

            foreach (var ft in familyTokens)
            {
                ft.RevokedAt = DateTime.UtcNow;
                ft.RevokedReason = "Token reuse detected";
            }
            await _db.SaveChangesAsync();
            throw new UnauthorizedAppException("Session compromised. Please log in again.");
        }

        if (existing.ExpiresAt <= DateTime.UtcNow || !existing.User.IsActive || existing.User.IsDeleted)
            throw new UnauthorizedAppException("Refresh token expired or account inactive.");

        var (newRaw, newEntity) = await IssueAsync(existing.User, deviceInfo, ipAddress, existing.FamilyId);
        existing.RevokedAt = DateTime.UtcNow;
        existing.RevokedReason = "Rotated";
        existing.ReplacedByTokenHash = newEntity.TokenHash;

        await _db.SaveChangesAsync();
        return (existing.User, newRaw, newEntity);
    }

    public async Task RevokeTokenAsync(string rawRefreshToken, string reason)
    {
        var hash = CryptoHelper.Sha256(rawRefreshToken);
        var token = await _db.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == hash);
        if (token != null && token.RevokedAt == null)
        {
            token.RevokedAt = DateTime.UtcNow;
            token.RevokedReason = reason;
            await _db.SaveChangesAsync();
        }
    }

    public async Task RevokeAllForUserAsync(Guid userId, string reason)
    {
        var tokens = await _db.RefreshTokens.Where(r => r.UserId == userId && r.RevokedAt == null).ToListAsync();
        foreach (var t in tokens)
        {
            t.RevokedAt = DateTime.UtcNow;
            t.RevokedReason = reason;
        }
        await _db.SaveChangesAsync();
    }
}