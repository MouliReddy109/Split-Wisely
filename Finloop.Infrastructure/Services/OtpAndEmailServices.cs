using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using Finloop.Application.Interfaces;
using Finloop.Domain.Entities;
using Finloop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Finloop.Infrastructure.Services;

public class OtpService : IOtpService
{
    private readonly AppDbContext _db;
    public OtpService(AppDbContext db) => _db = db;

    public async Task<string> GenerateAsync(Guid userId, string purpose, TimeSpan ttl, string? targetValue = null)
    {
        var existing = await _db.OtpCodes
            .Where(o => o.UserId == userId && o.Purpose == purpose && !o.IsUsed)
            .ToListAsync();
        foreach (var o in existing) o.IsUsed = true;

        var code = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
        _db.OtpCodes.Add(new OtpCode
        {
            UserId = userId,
            Purpose = purpose,
            CodeHash = CryptoHelper.Sha256(code),
            TargetValue = targetValue,
            ExpiresAt = DateTime.UtcNow.Add(ttl)
        });

        await _db.SaveChangesAsync();
        return code;
    }

    public async Task<(bool Valid, string? TargetValue)> VerifyAndConsumeAsync(Guid userId, string purpose, string rawCode)
    {
        var otp = await _db.OtpCodes
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(o => o.UserId == userId && o.Purpose == purpose && !o.IsUsed);

        if (otp == null || otp.ExpiresAt < DateTime.UtcNow || otp.Attempts >= 5)
            return (false, null);

        otp.Attempts += 1;
        if (otp.CodeHash != CryptoHelper.Sha256(rawCode.Trim()))
        {
            await _db.SaveChangesAsync();
            return (false, null);
        }

        otp.IsUsed = true;
        await _db.SaveChangesAsync();
        return (true, otp.TargetValue);
    }
}

public class SmtpEmailService : IEmailService
{
    private readonly IConfiguration _config;
    private readonly ILogger<SmtpEmailService> _logger;

    public SmtpEmailService(IConfiguration config, ILogger<SmtpEmailService> logger)
    {
        _config = config;
        _logger = logger;
    }

    public Task SendEmailVerificationAsync(string toEmail, string fullName, string otpCode, string verificationLink) =>
        SendHtmlAsync(toEmail, "Verify your Finloop email",
            $"<h2>Hi {WebUtility.HtmlEncode(fullName)},</h2><p>Your verification code is <b>{otpCode}</b>.</p><p>Or verify directly: <a href='{verificationLink}'>Verify Email</a></p>");

    public Task SendForgotPasswordAsync(string toEmail, string fullName, string otpCode, string resetLink) =>
        SendHtmlAsync(toEmail, "Reset your Finloop password",
            $"<h2>Hi {WebUtility.HtmlEncode(fullName)},</h2><p>Your password reset code is <b>{otpCode}</b> (valid for 10 minutes).</p><p>Reset link: <a href='{resetLink}'>Reset Password</a></p>");

    public Task SendPasswordResetConfirmationAsync(string toEmail, string fullName) =>
        SendHtmlAsync(toEmail, "Your Finloop password was reset",
            $"<p>Hi {WebUtility.HtmlEncode(fullName)}, your password has been reset successfully. All active sessions were signed out for your security.</p>");

    public Task SendPasswordChangedNotificationAsync(string toEmail, string fullName) =>
        SendHtmlAsync(toEmail, "Security Alert: Password Changed",
            $"<p>Hi {WebUtility.HtmlEncode(fullName)}, your account password was recently changed. If this was not you, reset your password immediately.</p>");

    private async Task SendHtmlAsync(string to, string subject, string htmlBody)
    {
        var host = _config["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(host) || host == "localhost-dev")
        {
            _logger.LogInformation("[DEV EMAIL] To: {To} | Subject: {Subject}", to, subject);
            return;
        }

        using var client = new SmtpClient(host, int.Parse(_config["Smtp:Port"] ?? "587"))
        {
            Credentials = new NetworkCredential(_config["Smtp:Username"], _config["Smtp:Password"]),
            EnableSsl = true
        };

        var mail = new MailMessage(_config["Smtp:From"] ?? "noreply@finloop.app", to, subject, htmlBody)
        {
            IsBodyHtml = true
        };
        await client.SendMailAsync(mail);
    }
}