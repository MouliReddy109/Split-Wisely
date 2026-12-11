using System.Net;

namespace SplitWisely.Endpoints;

public static class InviteDeepLinkEndpoints
{
    public static void MapInviteDeepLinks(this WebApplication app)
    {
        // Smart /join redirect: opens app if installed, otherwise routes Android -> Play Store, iOS -> App Store
        app.MapGet("/join", (HttpContext ctx, string? invite) =>
        {
            var ua = ctx.Request.Headers.UserAgent.ToString().ToLowerInvariant();
            var token = Uri.EscapeDataString(invite ?? string.Empty);

            const string androidPackage = "com.spliwisely.app";
            const string playStoreUrl = "https://play.google.com/store/apps/details?id=com.spliwisely.app";
            const string appStoreUrl = "https://apps.apple.com/app/id0000000000";
            const string webFallbackUrl = "https://split-wisely-zvlv.onrender.com";

            var isAndroid = ua.Contains("android");
            var isIos = ua.Contains("iphone") || ua.Contains("ipad") || ua.Contains("ipod");

            var storeUrl = isAndroid ? playStoreUrl : isIos ? appStoreUrl : webFallbackUrl;
            var encodedFallback = Uri.EscapeDataString(storeUrl);

            var launchUrl = isAndroid
                ? $"intent://sign-up?invite={token}#Intent;scheme=spliwisely;package={androidPackage};S.browser_fallback_url={encodedFallback};end"
                : $"spliwisely://sign-up?invite={token}";

            var safeLaunchUrl = WebUtility.HtmlEncode(launchUrl);
            var safeStoreUrl = WebUtility.HtmlEncode(storeUrl);
            var jsIsAndroid = isAndroid ? "true" : "false";
            var jsIsIos = isIos ? "true" : "false";

            var html = $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <title>Join Spli-Wisely</title>
              <style>
                body { font-family: system-ui, -apple-system, sans-serif; background: #0f172a; color: #f8fafc; display: flex; align-items: center; justify-content: center; min-height: 100vh; margin: 0; padding: 24px; text-align: center; }
                .card { max-width: 380px; width: 100%; background: #1e293b; padding: 28px 24px; border-radius: 16px; border: 1px solid #334155; }
                h1 { font-size: 22px; margin: 0 0 8px; }
                p { color: #94a3b8; font-size: 14px; line-height: 1.5; margin: 0 0 22px; }
                .btn { display: block; width: 100%; box-sizing: border-box; padding: 13px 16px; border-radius: 10px; font-weight: 700; text-decoration: none; margin-bottom: 10px; }
                .primary { background: #d97706; color: #fff; }
                .secondary { background: #334155; color: #f8fafc; }
              </style>
            </head>
            <body>
              <div class="card">
                <h1>You're invited to Spli-Wisely</h1>
                <p>Tap below to open Spli-Wisely or install the app to sync your shared group expenses.</p>
                <a id="openAppBtn" class="btn primary" href="{{safeLaunchUrl}}">Open Spli-Wisely App</a>
                <a class="btn secondary" href="{{safeStoreUrl}}">Download App</a>
              </div>
              <script>
                (function () {
                  var isAndroid = {{jsIsAndroid}};
                  var isIos = {{jsIsIos}};
                  var launchUrl = "{{launchUrl}}";
                  var storeUrl = "{{storeUrl}}";

                  if (isAndroid) {
                    window.location.href = launchUrl;
                  } else if (isIos) {
                    window.location.href = launchUrl;
                    setTimeout(function () {
                      if (!document.hidden) {
                        window.location.href = storeUrl;
                      }
                    }, 1500);
                  }
                })();
              </script>
            </body>
            </html>
            """;

            return Results.Content(html, "text/html");
        }).AllowAnonymous();

        // Android App Links verification
        app.MapGet("/.well-known/assetlinks.json", () =>
        {
            var payload = new[]
            {
                new
                {
                    relation = new[] { "delegate_permission/common.handle_all_urls" },
                    target = new
                    {
                        @namespace = "android_app",
                        package_name = "com.spliwisely.app",
                        sha256_cert_fingerprints = new[]
                        {
                            "REPLACE_WITH_YOUR_SHA256_SIGNING_FINGERPRINT"
                        }
                    }
                }
            };
            return Results.Json(payload);
        }).AllowAnonymous();

        // iOS Universal Links verification
        app.MapGet("/.well-known/apple-app-site-association", () =>
        {
            var payload = new
            {
                applinks = new
                {
                    apps = Array.Empty<string>(),
                    details = new[]
                    {
                        new
                        {
                            appID = "REPLACE_WITH_TEAM_ID.com.spliwisely.app",
                            paths = new[] { "/join", "/join/*" }
                        }
                    }
                }
            };
            return Results.Json(payload);
        }).AllowAnonymous();
    }
}
