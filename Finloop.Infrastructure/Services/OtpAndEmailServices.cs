using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
        SendHtmlAsync(toEmail, "Reset your Split Wisely password",
            $"<h2>Hi {WebUtility.HtmlEncode(fullName)},</h2><p>Your password reset code is:</p><p style='font-size:28px;font-weight:700;letter-spacing:4px;color:#059669;margin:16px 0'>{WebUtility.HtmlEncode(otpCode)}</p><p>This code is valid for <b>2 minutes</b>. Enter it in the Split Wisely app to set your new password.</p><p>If you did not request this, you can safely ignore this email.</p>");

    public Task SendPasswordResetConfirmationAsync(string toEmail, string fullName) =>
        SendHtmlAsync(toEmail, "Your Split Wisely password was reset",
            $"<p>Hi {WebUtility.HtmlEncode(fullName)}, your password has been reset successfully. All active sessions were signed out for your security.</p>");

    public Task SendPasswordChangedNotificationAsync(string toEmail, string fullName) =>
        SendHtmlAsync(toEmail, "Security Alert: Password Changed",
            $"<p>Hi {WebUtility.HtmlEncode(fullName)}, your account password was recently changed. If this was not you, reset your password immediately.</p>");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private async Task SendHtmlAsync(string to, string subject, string htmlBody)
    {
        var resendKey = Environment.GetEnvironmentVariable("RESEND_API_KEY");
        var brevoKey = Environment.GetEnvironmentVariable("BREVO_API_KEY");
        var username =
            Environment.GetEnvironmentVariable("SMTP_EMAIL") ??
            Environment.GetEnvironmentVariable("SMTP_USERNAME") ??
            Environment.GetEnvironmentVariable("SMTP_USER") ??
            Environment.GetEnvironmentVariable("Smtp__Username");
        var from =
            Environment.GetEnvironmentVariable("SMTP_FROM") ??
            Environment.GetEnvironmentVariable("Smtp__From") ??
            username ??
            "noreply@splitwisely.app";

        if (!string.IsNullOrWhiteSpace(resendKey))
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resendKey.Trim());
            req.Content = new StringContent(
                JsonSerializer.Serialize(new { from, to = new[] { to }, subject, html = htmlBody }),
                Encoding.UTF8,
                "application/json");
            var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
            {
                var errBody = await res.Content.ReadAsStringAsync();
                _logger.LogError("[EMAIL] Resend API failed ({Status}): {Body}", (int)res.StatusCode, errBody);
                throw new InvalidOperationException("Email provider failed.");
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(brevoKey))
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            req.Headers.Add("api-key", brevoKey.Trim());
            req.Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    sender = new { name = "Split Wisely", email = from },
                    to = new[] { new { email = to } },
                    subject,
                    htmlContent = htmlBody
                }),
                Encoding.UTF8,
                "application/json");
            var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
            {
                var errBody = await res.Content.ReadAsStringAsync();
                _logger.LogError("[EMAIL] Brevo API failed ({Status}): {Body}", (int)res.StatusCode, errBody);
                throw new InvalidOperationException("Email provider failed.");
            }
            return;
        }

        var password =
            Environment.GetEnvironmentVariable("SMTP_PASSWORD") ??
            Environment.GetEnvironmentVariable("Smtp__Password");
        var host =
            Environment.GetEnvironmentVariable("SMTP_HOST") ??
            Environment.GetEnvironmentVariable("Smtp__Host") ??
            (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password) ? "smtp.gmail.com" : null);
        var portRaw =
            Environment.GetEnvironmentVariable("SMTP_PORT") ??
            Environment.GetEnvironmentVariable("Smtp__Port") ??
            "587";

        if (string.IsNullOrWhiteSpace(host) || host == "localhost-dev" || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            _logger.LogError("[EMAIL] Email env vars (BREVO_API_KEY, RESEND_API_KEY, or SMTP_EMAIL/SMTP_PASSWORD) are not configured. Cannot send email to {To}.", to);
            throw new InvalidOperationException("Email service is not configured.");
        }

        using var client = new SmtpClient(host, int.TryParse(portRaw, out var p) ? p : 587)
        {
            Credentials = new NetworkCredential(username, password),
            EnableSsl = true,
            Timeout = 15000
        };

        var mail = new MailMessage(from, to, subject, htmlBody)
        {
            IsBodyHtml = true
        };
        try
        {
            await client.SendMailAsync(mail).WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[EMAIL] Failed sending email to {To} via {Host}:{Port}", to, host, portRaw);
            throw;
        }
    }
}