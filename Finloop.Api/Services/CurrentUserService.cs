using System.Security.Claims;
using Finloop.Application.Interfaces;

namespace Finloop.Api.Services;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _http;
    public CurrentUserService(IHttpContextAccessor http) => _http = http;

    public Guid? UserId => Guid.TryParse(_http.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string? Email => _http.HttpContext?.User?.FindFirstValue(ClaimTypes.Email);
    public string IpAddress => _http.HttpContext?.Connection?.RemoteIpAddress?.ToString() ?? "unknown";
    public string UserAgent => _http.HttpContext?.Request?.Headers.UserAgent.ToString() ?? "unknown";
    public bool IsAuthenticated => _http.HttpContext?.User?.Identity?.IsAuthenticated ?? false;
}