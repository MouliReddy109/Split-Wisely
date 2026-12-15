using System.Diagnostics;
using System.Security.Claims;
using Finloop.Application.Common;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Serilog.Context;

namespace Finloop.Api.Middleware;

public class CorrelationAndSecurityMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationAndSecurityMiddleware> _logger;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    private static readonly string[] ExemptApiPaths =
    [
        "/api/v1/auth/google/start",
        "/api/v1/auth/google/callback",
        "/api/v1/auth/verify-email"
    ];

    public CorrelationAndSecurityMiddleware(
        RequestDelegate next,
        ILogger<CorrelationAndSecurityMiddleware> logger,
        IConfiguration config,
        IHostEnvironment env)
    {
        _next = next;
        _logger = logger;
        _config = config;
        _env = env;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
        context.Items["CorrelationId"] = correlationId;
        context.Response.Headers["X-Correlation-ID"] = correlationId;
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";

        var path = context.Request.Path.Value ?? string.Empty;
        if (!_env.IsEnvironment("Testing")
            && !HttpMethods.IsOptions(context.Request.Method)
            && path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
            && !ExemptApiPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            var expectedClient = _config["Security:AppClientId"] ?? "spliwisely-mobile-v1";
            var actualClient = context.Request.Headers["X-App-Client"].FirstOrDefault();
            if (!string.Equals(actualClient, expectedClient, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Forbidden: unauthorized client.", correlationId: correlationId));
                return;
            }
        }

        var sw = Stopwatch.StartNew();
        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("UserId", context.User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous"))
        {
            await _next(context);
            sw.Stop();
            _logger.LogInformation("HTTP {Method} {Path} responded {StatusCode} in {ElapsedMs}ms",
                context.Request.Method, context.Request.Path, context.Response.StatusCode, sw.ElapsedMilliseconds);
        }
    }
}

public class TokenVersionValidationMiddleware
{
    private readonly RequestDelegate _next;
    public TokenVersionValidationMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var idClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var tvClaim = context.User.FindFirstValue("tv");
            if (Guid.TryParse(idClaim, out var userId) && int.TryParse(tvClaim, out var tokenVersion))
            {
                var user = await db.Users.AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.IsDeleted, u.TokenVersion })
                    .FirstOrDefaultAsync();

                if (user == null || !user.IsActive || user.IsDeleted || user.TokenVersion != tokenVersion)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(
                        ApiResponse<object>.Fail("Session invalidated. Please sign in again.", correlationId: context.Items["CorrelationId"]?.ToString()));
                    return;
                }
            }
        }
        await _next(context);
    }
}

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var correlationId = httpContext.Items["CorrelationId"]?.ToString();
        var (status, message) = exception switch
        {
            AppException appEx => (appEx.StatusCode, appEx.Message),
            DbUpdateConcurrencyException => (409, "The record was modified by another session. Refresh and retry."),
            _ => (500, "An unexpected server error occurred.")
        };

        if (status >= 500) _logger.LogError(exception, "Unhandled exception (CorrelationId: {CorrelationId})", correlationId);
        else _logger.LogWarning("Handled domain error {Status}: {Message}", status, message);

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(ApiResponse<object>.Fail(message, correlationId: correlationId), cancellationToken);
        return true;
    }
}