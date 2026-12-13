using System.Net;
using Finloop.Domain.Entities;
using Finloop.Application.Interfaces;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Endpoints;

public static class InviteDeepLinkEndpoints
{
    public static void MapInviteDeepLinkEndpoints(this WebApplication app)
    {
        app.MapGet("/.well-known/assetlinks.json", (IConfiguration config) =>
        {
            var packageName = config["DeepLinks:AndroidPackageName"] ?? "com.mouli.splitwisely";
            var sha256 = config["DeepLinks:AndroidSha256CertFingerprint"]
                ?? "FA:C6:17:45:DC:09:03:78:6F:B9:ED:E6:2A:96:2B:39:9F:73:48:F0:BB:6F:89:9B:83:32:66:75:91:03:3B:9C";

            var payload = new[]
            {
                new
                {
                    relation = new[] { "delegate_permission/common.handle_all_urls" },
                    target = new
                    {
                        @namespace = "android_app",
                        package_name = packageName,
                        sha256_cert_fingerprints = new[] { sha256 }
                    }
                }
            };
            return Results.Json(payload);
        }).AllowAnonymous();

        app.MapGet("/.well-known/apple-app-site-association", (IConfiguration config) =>
        {
            var appId = config["DeepLinks:AppleAppId"] ?? "TEAMID.com.mouli.splitwisely";
            var payload = new
            {
                applinks = new
                {
                    apps = Array.Empty<string>(),
                    details = new[]
                    {
                        new { appID = appId, paths = new[] { "/join", "/join/*", "/reset-password", "/reset-password/*" } }
                    }
                }
            };
            return Results.Json(payload);
        }).AllowAnonymous();

        app.MapGet("/join", async (HttpContext ctx, AppDbContext db, IConfiguration config) =>
        {
            var token = !string.IsNullOrWhiteSpace(ctx.Request.Query["invite"])
                ? ctx.Request.Query["invite"].ToString()
                : ctx.Request.Query["token"].ToString();
            var name = ctx.Request.Query["name"].ToString();
            var phone = ctx.Request.Query["phone"].ToString();
            var email = ctx.Request.Query["email"].ToString();

            if (!string.IsNullOrWhiteSpace(token))
            {
                var invitedUser = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(u => !u.IsRegistered && u.InviteToken == token.Trim());
                if (invitedUser != null)
                {
                    if (string.IsNullOrWhiteSpace(name)) name = invitedUser.FullName;
                    if (string.IsNullOrWhiteSpace(phone)) phone = invitedUser.PhoneNumber ?? "";
                    if (string.IsNullOrWhiteSpace(email)
                        && invitedUser.Email != null
                        && !invitedUser.Email.EndsWith("@invite.spliwisely.local", StringComparison.OrdinalIgnoreCase)
                        && !invitedUser.Email.EndsWith("@invite.finloop.local", StringComparison.OrdinalIgnoreCase))
                    {
                        email = invitedUser.Email;
                    }
                }
            }

            var scheme = config["DeepLinks:AppScheme"] ?? "splitwisely";
            var packageName = config["DeepLinks:AndroidPackageName"] ?? "com.mouli.splitwisely";

            var qs = $"invite={Uri.EscapeDataString(token)}&token={Uri.EscapeDataString(token)}&name={Uri.EscapeDataString(name)}&phone={Uri.EscapeDataString(phone)}&email={Uri.EscapeDataString(email)}";
            var customSchemeUrl = $"{scheme}://join?{qs}";

            var baseUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            var webFallbackUrl = $"{baseUrl}/join?{qs}";
            var androidIntentUrl = $"intent://join?{qs}#Intent;scheme={scheme};package={packageName};S.browser_fallback_url={Uri.EscapeDataString(webFallbackUrl)};end";

            var safeToken = WebUtility.HtmlEncode(token);
            var safeCustomScheme = WebUtility.HtmlEncode(customSchemeUrl);
            var safeAndroidIntent = WebUtility.HtmlEncode(androidIntentUrl);

            var html = $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Join Spli-Wisely</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; background: #0f172a; color: #f8fafc; margin: 0; padding: 20px; display: flex; justify-content: center; align-items: center; min-height: 100vh; }
    .card { background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 24px; max-width: 420px; width: 100%; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }
    h1 { margin: 0 0 6px; font-size: 22px; }
    p { color: #94a3b8; font-size: 14px; line-height: 1.5; margin: 0 0 18px; }
    .btn { display: block; width: 100%; box-sizing: border-box; text-align: center; padding: 13px 16px; border-radius: 10px; font-weight: 700; font-size: 15px; text-decoration: none; border: none; cursor: pointer; margin-bottom: 10px; }
    .btn-primary { background: #10b981; color: #052e16; }
    .btn-secondary { background: #334155; color: #f8fafc; }
    label { display: block; font-size: 12px; color: #cbd5e1; margin: 10px 0 4px; font-weight: 600; }
    input { width: 100%; box-sizing: border-box; padding: 11px 12px; border-radius: 8px; border: 1px solid #475569; background: #0f172a; color: #f8fafc; font-size: 14px; }
    .divider { text-align: center; color: #64748b; font-size: 12px; margin: 16px 0; }
    .status { padding: 10px 12px; border-radius: 8px; font-size: 13px; margin-top: 12px; display: none; }
    .status.ok { display: block; background: #064e3b; color: #a7f3d0; border: 1px solid #10b981; }
    .status.err { display: block; background: #7f1d1d; color: #fecaca; border: 1px solid #ef4444; }
  </style>
</head>
<body>
  <div class="card">
    <h1>You're invited to Spli-Wisely!</h1>
    <p>Create your account below to accept the invite and sync your group expenses automatically.</p>

    <form id="claimForm" autocomplete="off">
      <input type="hidden" id="inviteToken" value="{{safeToken}}" />
      <label>Full Name</label>
      <input type="text" id="fullName" placeholder="Enter your full name" required />
      <label>Email</label>
      <input type="email" id="email" placeholder="you@example.com" required />
      <label>Create Password (min 8 chars, upper, lower, number, symbol)</label>
      <input type="password" id="password" placeholder="Create a password" required />
      <button type="submit" class="btn btn-primary" style="margin-top: 14px;">Create Account &amp; Accept Invite</button>
    </form>

    <div id="statusBox" class="status"></div>

    <div class="divider">Already installed the standalone app?</div>
    <a id="openAppBtn" href="{{safeCustomScheme}}" class="btn btn-secondary">Open in Spli-Wisely App</a>
  </div>

  <script>
    const isAndroid = /Android/i.test(navigator.userAgent || "");
    document.getElementById("openAppBtn").href = isAndroid ? "{{safeAndroidIntent}}" : "{{safeCustomScheme}}";

    document.getElementById("claimForm").addEventListener("submit", async (e) => {
      e.preventDefault();
      const statusBox = document.getElementById("statusBox");
      statusBox.className = "status";
      statusBox.textContent = "Creating account...";
      statusBox.style.display = "block";

      const params = new URLSearchParams(window.location.search);
      const tokenVal = document.getElementById("inviteToken").value.trim() || params.get("invite") || params.get("token") || null;

      try {
        const res = await fetch("/api/v1/auth/register", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            fullName: document.getElementById("fullName").value.trim(),
            email: document.getElementById("email").value.trim(),
            phone: null,
            password: document.getElementById("password").value,
            defaultCurrency: "INR",
            inviteToken: tokenVal
          })
        });
        const data = await res.json();
        if (!res.ok || !data.success) {
          const errDetail = data.errors ? Object.values(data.errors).flat().join("; ") : "";
          throw new Error(errDetail || data.message || "Registration failed");
        }
        statusBox.className = "status ok";
        statusBox.textContent = "Account created and linked to your group! Open Expo Go / Spli-Wisely and tap Log In with your email and password.";
      } catch (err) {
        statusBox.className = "status err";
        statusBox.textContent = err.message;
      }
    });
  </script>
</body>
</html>
""";
            return Results.Content(html, "text/html");
        }).AllowAnonymous();

        app.MapGet("/verify", async (HttpContext ctx, UserManager<ApplicationUser> userManager, IOtpService otpService) =>
        {
            var email = ctx.Request.Query["email"].ToString().Trim().ToLowerInvariant();
            var code = ctx.Request.Query["code"].ToString().Trim();

            var verified = false;
            var message = "Invalid or expired verification link. Please request a new verification email from Account Settings.";

            if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(code))
            {
                var user = await userManager.FindByEmailAsync(email);
                if (user != null)
                {
                    if (user.EmailConfirmed)
                    {
                        verified = true;
                        message = "Your email address is already verified. You can return to Split Wisely.";
                    }
                    else
                    {
                        var (valid, _) = await otpService.VerifyAndConsumeAsync(user.Id, "EmailVerification", code);
                        if (valid)
                        {
                            user.EmailConfirmed = true;
                            await userManager.UpdateAsync(user);
                            verified = true;
                            message = "Your email address has been verified! Return to the Split Wisely app — your profile will update automatically.";
                        }
                    }
                }
            }

            var title = verified ? "Email Verified" : "Verification Failed";
            var badgeBg = verified ? "#064e3b" : "#7f1d1d";
            var badgeFg = verified ? "#6ee7b7" : "#fca5a5";
            var safeMsg = WebUtility.HtmlEncode(message);

            var html = $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{title}} - Split Wisely</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; background: #0f172a; color: #f8fafc; margin: 0; padding: 20px; display: flex; justify-content: center; align-items: center; min-height: 100vh; }
    .card { background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 28px; max-width: 420px; width: 100%; text-align: center; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }
    .badge { display: inline-block; padding: 6px 12px; border-radius: 999px; font-size: 13px; font-weight: 600; background: {{badgeBg}}; color: {{badgeFg}}; margin-bottom: 14px; }
    h1 { font-size: 22px; margin: 0 0 10px; }
    p { color: #cbd5e1; font-size: 14px; line-height: 1.5; margin: 0; }
  </style>
</head>
<body>
  <div class="card">
    <div class="badge">{{title}}</div>
    <h1>{{title}}</h1>
    <p>{{safeMsg}}</p>
  </div>
</body>
</html>
""";
            return Results.Content(html, "text/html");
        }).AllowAnonymous();

        app.MapGet("/reset-password", (HttpContext ctx, IConfiguration config) =>
        {
            var email = ctx.Request.Query["email"].ToString();
            var code = ctx.Request.Query["code"].ToString();
            var scheme = config["DeepLinks:AppScheme"] ?? "spliwisely";
            var qs = $"email={Uri.EscapeDataString(email)}&code={Uri.EscapeDataString(code)}";
            var customSchemeUrl = $"{scheme}://reset-password?{qs}";
            var safeCustomScheme = WebUtility.HtmlEncode(customSchemeUrl);
            var safeEmail = WebUtility.HtmlEncode(email);
            var safeCode = WebUtility.HtmlEncode(code);

            var html = $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Reset Password - Split Wisely</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; background: #0f172a; color: #f8fafc; margin: 0; padding: 20px; display: flex; justify-content: center; align-items: center; min-height: 100vh; }
    .card { background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 24px; max-width: 420px; width: 100%; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }
    h1 { font-size: 20px; margin: 0 0 8px; }
    p { color: #94a3b8; font-size: 14px; line-height: 1.5; margin: 0 0 16px; }
    label { display: block; font-size: 12px; font-weight: 600; color: #cbd5e1; margin-bottom: 6px; }
    input { width: 100%; box-sizing: border-box; padding: 10px 12px; border-radius: 8px; border: 1px solid #475569; background: #0f172a; color: #f8fafc; font-size: 14px; margin-bottom: 14px; }
    .btn { display: block; width: 100%; box-sizing: border-box; text-align: center; background: #059669; color: #fff; font-weight: 600; padding: 12px; border-radius: 8px; border: none; cursor: pointer; text-decoration: none; font-size: 15px; }
    .btn-secondary { background: #334155; margin-bottom: 16px; }
    .status { margin-top: 12px; font-size: 13px; padding: 10px; border-radius: 8px; display: none; }
    .status.ok { display: block; background: #064e3b; color: #6ee7b7; }
    .status.err { display: block; background: #7f1d1d; color: #fca5a5; }
  </style>
</head>
<body>
  <div class="card">
    <h1>Reset your password</h1>
    <p>Open the Split Wisely app or set your new password below.</p>
    <a class="btn btn-secondary" href="{{safeCustomScheme}}">Open Split Wisely App</a>
    <form id="resetForm">
      <input type="hidden" id="email" value="{{safeEmail}}" />
      <input type="hidden" id="code" value="{{safeCode}}" />
      <label for="newPassword">New Password</label>
      <input type="password" id="newPassword" minlength="8" required placeholder="At least 8 characters" />
      <label for="confirmPassword">Confirm New Password</label>
      <input type="password" id="confirmPassword" minlength="8" required placeholder="Re-enter new password" />
      <button type="submit" class="btn">Reset Password</button>
    </form>
    <div id="statusBox" class="status"></div>
  </div>
  <script>
    setTimeout(function() { window.location.href = "{{safeCustomScheme}}"; }, 250);
    document.getElementById("resetForm").addEventListener("submit", async function(e) {
      e.preventDefault();
      const statusBox = document.getElementById("statusBox");
      const pw = document.getElementById("newPassword").value;
      const cpw = document.getElementById("confirmPassword").value;
      if (pw !== cpw) {
        statusBox.className = "status err";
        statusBox.textContent = "Passwords do not match.";
        return;
      }
      try {
        const res = await fetch("/api/v1/auth/reset-password", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            email: document.getElementById("email").value,
            code: document.getElementById("code").value,
            newPassword: pw
          })
        });
        const data = await res.json();
        if (!res.ok || !data.success) throw new Error(data.message || "Reset failed");
        statusBox.className = "status ok";
        statusBox.textContent = "Password updated! You can now sign in on Split Wisely.";
      } catch (err) {
        statusBox.className = "status err";
        statusBox.textContent = err.message;
      }
    });
  </script>
</body>
</html>
""";
            return Results.Content(html, "text/html");
        }).AllowAnonymous();

        app.MapGet("/verify", async (HttpContext ctx, UserManager<ApplicationUser> userManager, IOtpService otpService) =>
        {
            var email = ctx.Request.Query["email"].ToString().Trim().ToLowerInvariant();
            var code = ctx.Request.Query["code"].ToString().Trim();

            var verified = false;
            var message = "Invalid or expired verification link. Please request a new verification email from Account Settings.";

            if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(code))
            {
                var user = await userManager.FindByEmailAsync(email);
                if (user != null)
                {
                    if (user.EmailConfirmed)
                    {
                        verified = true;
                        message = "Your email address is already verified. You can return to Split Wisely.";
                    }
                    else
                    {
                        var (valid, _) = await otpService.VerifyAndConsumeAsync(user.Id, "EmailVerification", code);
                        if (valid)
                        {
                            user.EmailConfirmed = true;
                            await userManager.UpdateAsync(user);
                            verified = true;
                            message = "Your email address has been verified! Return to the Split Wisely app — your profile will update automatically.";
                        }
                    }
                }
            }

            var title = verified ? "Email Verified" : "Verification Failed";
            var badgeBg = verified ? "#064e3b" : "#7f1d1d";
            var badgeFg = verified ? "#6ee7b7" : "#fca5a5";
            var safeMsg = WebUtility.HtmlEncode(message);

            var html = $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{{title}} - Split Wisely</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; background: #0f172a; color: #f8fafc; margin: 0; padding: 20px; display: flex; justify-content: center; align-items: center; min-height: 100vh; }
    .card { background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 28px; max-width: 420px; width: 100%; text-align: center; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }
    .badge { display: inline-block; padding: 6px 12px; border-radius: 999px; font-size: 13px; font-weight: 600; background: {{badgeBg}}; color: {{badgeFg}}; margin-bottom: 14px; }
    h1 { font-size: 22px; margin: 0 0 10px; }
    p { color: #cbd5e1; font-size: 14px; line-height: 1.5; margin: 0; }
  </style>
</head>
<body>
  <div class="card">
    <div class="badge">{{title}}</div>
    <h1>{{title}}</h1>
    <p>{{safeMsg}}</p>
  </div>
</body>
</html>
""";
            return Results.Content(html, "text/html");
        }).AllowAnonymous();
    }
}