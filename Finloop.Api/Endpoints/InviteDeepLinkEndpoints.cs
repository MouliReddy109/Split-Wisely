using System.Net;
using Finloop.Infrastructure.Persistence;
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
                        new { appID = appId, paths = new[] { "/join", "/join/*" } }
                    }
                }
            };
            return Results.Json(payload);
        }).AllowAnonymous();

        app.MapGet("/join", async (HttpContext ctx, AppDbContext db, IConfiguration config) =>
        {
            var token = !string.IsNullOrWhiteSpace(ctx.Request.Query["invite"]) ? ctx.Request.Query["invite"].ToString() : ctx.Request.Query["token"].ToString();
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
                    if (string.IsNullOrWhiteSpace(email) && invitedUser.Email != null && !invitedUser.Email.EndsWith("@invite.finloop.local"))
                        email = invitedUser.Email;
                }
            }

            var scheme = config["DeepLinks:AppScheme"] ?? "splitwisely";
            var packageName = config["DeepLinks:AndroidPackageName"] ?? "com.mouli.splitwisely";

            var qs = $"invite={Uri.EscapeDataString(token)}&token={Uri.EscapeDataString(token)}&name={Uri.EscapeDataString(name)}&phone={Uri.EscapeDataString(phone)}&email={Uri.EscapeDataString(email)}";
            var customSchemeUrl = $"{scheme}://join?{qs}";

            var baseUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            var webFallbackUrl = $"{baseUrl}/join?{qs}";
            var androidIntentUrl = $"intent://join?{qs}#Intent;scheme={scheme};package={packageName};S.browser_fallback_url={Uri.EscapeDataString(webFallbackUrl)};end";

            var safeName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(name) ? "Friend" : name);
            var safePhone = WebUtility.HtmlEncode(phone);
            var safeEmail = WebUtility.HtmlEncode(email);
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
    <h1>Hi {{safeName}}, you're invited!</h1>
    <p>Create your Spli-Wisely account below to accept the invite and sync your group expenses automatically.</p>

    <form id="claimForm">
      <input type="hidden" id="inviteToken" value="{{safeToken}}" />
      <label>Full Name</label>
      <input type="text" id="fullName" value="{{safeName}}" required />
      <label>Email</label>
      <input type="email" id="email" value="{{safeEmail}}" placeholder="you@example.com" required />
      <label>Phone Number</label>
      <input type="tel" id="phone" value="{{safePhone}}" placeholder="+919876543210" />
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

      try {
        const res = await fetch("/api/v1/auth/register", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            fullName: document.getElementById("fullName").value.trim(),
            email: document.getElementById("email").value.trim(),
            phone: document.getElementById("phone").value.trim() || null,
            password: document.getElementById("password").value,
            defaultCurrency: "INR",
            inviteToken: (document.getElementById("inviteToken").value.trim() || new URLSearchParams(window.location.search).get("invite") || new URLSearchParams(window.location.search).get("token") || null)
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
    }
}