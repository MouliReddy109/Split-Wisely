using System.Net.Http.Json;
using Finloop.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Finloop.Infrastructure.Services;

public class ExpoPushService : IExpoPushService
{
    private readonly HttpClient _http;
    private readonly ILogger<ExpoPushService> _logger;

    public ExpoPushService(HttpClient http, ILogger<ExpoPushService> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task SendToUsersAsync(
        IEnumerable<string> expoPushTokens,
        string title,
        string body,
        string channelId = "expenses",
        object? data = null)
    {
        var tokens = expoPushTokens
            .Where(t => !string.IsNullOrWhiteSpace(t) &&
                        (t.StartsWith("ExponentPushToken[", StringComparison.Ordinal) ||
                         t.StartsWith("ExpoPushToken[", StringComparison.Ordinal)))
            .Distinct()
            .ToList();

        if (tokens.Count == 0) return;

        var messages = tokens.Select(token => new
        {
            to = token,
            title,
            body,
            sound = "default",
            channelId,
            priority = "high",
            data = data ?? new { }
        }).ToList();

        try
        {
            using var res = await _http.PostAsJsonAsync("https://exp.host/--/api/v2/push/send", messages);
            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync();
                _logger.LogWarning("Expo push send failed ({Status}): {Error}", (int)res.StatusCode, err);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Expo push send threw an exception");
        }
    }
}
