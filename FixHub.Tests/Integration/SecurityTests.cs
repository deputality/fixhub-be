using System.Net;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

[Collection("api")]
public class SecurityTests : IntegrationTestBase
{
    public SecurityTests(ApiFixture fixture) : base(fixture)
    {
    }

    private sealed record Changed(string Token);

    [Fact]
    public async Task Password_change_ends_old_sessions_and_returns_working_token()
    {
        var (oldToken, _) = await RegisterAsync("Client");

        var response = await Client.CallAsync(HttpMethod.Post, "/api/profile/password",
            new { currentPassword = Password, newPassword = "NewPass98765" }, oldToken);
        response.EnsureSuccessStatusCode();
        var newToken = (await response.ReadAsync<Changed>()).Token;

        var old = await Client.CallAsync(HttpMethod.Get, "/api/profile", token: oldToken);
        var fresh = await Client.CallAsync(HttpMethod.Get, "/api/profile", token: newToken);

        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task Sql_injection_in_search_is_treated_as_plain_text()
    {
        var admin = await LoginAdminAsync();
        var attack = Uri.EscapeDataString("' OR '1'='1");

        var catalog = await Client.CallAsync(HttpMethod.Get, $"/api/catalog?search={attack}");
        var users = await Client.CallAsync(HttpMethod.Get, $"/api/admin/users?search={attack}", token: admin);

        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.OK, users.StatusCode);
        Assert.Equal(0, (await users.ReadAsync<PagedResult<object>>()).TotalCount);
    }

    [Fact]
    public async Task Api_responses_forbid_scripts()
    {
        var response = await Client.CallAsync(HttpMethod.Get, "/api/catalog");

        Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }
}
