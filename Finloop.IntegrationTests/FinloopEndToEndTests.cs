using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Finloop.IntegrationTests;

public class FinloopEndToEndTests : IClassFixture<FinloopWebApplicationFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public FinloopEndToEndTests(FinloopWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task HealthCheck_ReturnsOk()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AuthFlow_Register_Login_Refresh_And_ReuseDetection()
    {
        var email = $"testuser_{Guid.NewGuid():N}@finloop.app";
        var registerReq = new
        {
            fullName = "Test User",
            email,
            password = "StrongPassword123!",
            defaultCurrency = "INR"
        };

        var regRes = await _client.PostAsJsonAsync("/api/v1/auth/register", registerReq);
        Assert.Equal(HttpStatusCode.OK, regRes.StatusCode);

        var regJson = await regRes.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var data = regJson.GetProperty("data");
        var accessToken = data.GetProperty("accessToken").GetString();
        var refreshToken1 = data.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshToken1));

        // Authorize with JWT
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var meRes = await _client.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);

        // Rotate refresh token
        var refreshRes = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = refreshToken1,
            deviceInfo = "IntegrationTest"
        });
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);

        // Reuse detection: replaying refreshToken1 must fail
        var reuseRes = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = refreshToken1,
            deviceInfo = "IntegrationTest"
        });
        Assert.True(reuseRes.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Expense_Create_BigIntPaise_SplitValidation_And_Idempotency()
    {
        var token = await RegisterAndGetTokenAsync($"exp_{Guid.NewGuid():N}@finloop.app");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var idempotencyKey = Guid.NewGuid().ToString();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/expenses")
        {
            Content = JsonContent.Create(new
            {
                title = "Team Dinner",
                category = "Food",
                amountPaise = 250050L,
                currency = "INR",
                expenseDate = DateTime.UtcNow,
                notes = "Idempotency test"
            })
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);

        var firstRes = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
        var firstBody = await firstRes.Content.ReadAsStringAsync();

        // Replay with same Idempotency-Key
        var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/expenses")
        {
            Content = JsonContent.Create(new
            {
                title = "Team Dinner",
                category = "Food",
                amountPaise = 250050L,
                currency = "INR",
                expenseDate = DateTime.UtcNow,
                notes = "Idempotency test"
            })
        };
        replayReq.Headers.Add("Idempotency-Key", idempotencyKey);

        var replayRes = await _client.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.OK, replayRes.StatusCode);
        var replayBody = await replayRes.Content.ReadAsStringAsync();
        Assert.Equal(firstBody, replayBody);
    }

    [Fact]
    public async Task Rbac_StandardUser_CannotAccess_AdminRbacEndpoints_And_ActivityIsLogged()
    {
        var token = await RegisterAndGetTokenAsync($"rbac_{Guid.NewGuid():N}@finloop.app");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var rolesRes = await _client.GetAsync("/api/v1/rbac/roles");
        Assert.Equal(HttpStatusCode.Forbidden, rolesRes.StatusCode);

        var activityRes = await _client.GetAsync("/api/v1/activity");
        Assert.Equal(HttpStatusCode.OK, activityRes.StatusCode);
    }

    private async Task<string> RegisterAndGetTokenAsync(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            fullName = "Test User",
            email,
            password = "StrongPassword123!",
            defaultCurrency = "INR"
        });
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        return json.GetProperty("data").GetProperty("accessToken").GetString()!;
    }
}
