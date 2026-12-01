using System.Net;
using System.Text.RegularExpressions;
using FixHub.Api.Common;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

// Строгая проверка адреса и подтверждение почты по ссылке из письма
[Collection("api")]
public class EmailConfirmationTests : IntegrationTestBase
{
    // приложение, где подтверждение почты включено
    private readonly HttpClient _strict;

    public EmailConfirmationTests(ApiFixture fixture) : base(fixture)
    {
        _strict = fixture.CreateStrictClient();
    }

    private Task<HttpResponseMessage> RegisterRawAsync(HttpClient client, string email, string role = "Client") =>
        client.CallAsync(HttpMethod.Post, "/api/auth/register", new
        {
            email,
            password = Password,
            fullName = "Test User",
            role
        });

    private async Task<(string Email, AuthResponse Auth)> RegisterStrictAsync(string role = "Client")
    {
        var email = UniqueEmail(role.ToLowerInvariant());
        var response = await RegisterRawAsync(_strict, email, role);
        response.EnsureSuccessStatusCode();
        return (email, await response.ReadAsync<AuthResponse>());
    }

    // Токен лежит в ссылке из письма: .../confirm-email?token=<64 символа>
    private string TokenFromLastEmail(string email)
    {
        var mail = Emails.To(email).Last();
        var match = Regex.Match(mail.Body, @"/confirm-email\?token=([0-9a-f]+)");
        Assert.True(match.Success, "В письме нет ссылки для подтверждения почты");
        return match.Groups[1].Value;
    }

    private Task<HttpResponseMessage> ConfirmAsync(string token) =>
        _strict.CallAsync(HttpMethod.Post, "/api/auth/confirm-email", new { token });

    private Task<HttpResponseMessage> TryCreateServiceAsync(string token, int categoryId) =>
        _strict.CallAsync(HttpMethod.Post, "/api/performer/services", new
        {
            categoryId, title = UniqueTitle(), description = "Описание", price = 50, unit = "Hour"
        }, token);

    [Theory]
    [InlineData("лывлфыовдлфоцд@mail.com")]
    [InlineData("user@mail")]
    [InlineData("a..b@mail.com")]
    [InlineData(".a@mail.com")]
    [InlineData("a.@mail.com")]
    [InlineData("a@-mail.com")]
    [InlineData("a b@mail.com")]
    [InlineData("user@почта.рф")]
    public async Task Registration_rejects_fake_or_non_latin_addresses(string email)
    {
        var response = await RegisterRawAsync(Client, email);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Registration_accepts_a_normal_address_with_dots_plus_and_subdomains()
    {
        var response = await RegisterRawAsync(Client, $"john.doe+{Guid.NewGuid():N}@mail.co.uk");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Registration_sends_a_confirmation_email_and_user_starts_unconfirmed()
    {
        var (email, auth) = await RegisterStrictAsync();

        Assert.False(auth.User.EmailConfirmed);
        var mail = Assert.Single(Emails.To(email));
        Assert.Contains("/confirm-email?token=", mail.Body);

        // входить можно и без подтверждения
        var login = await _strict.CallAsync(HttpMethod.Post, "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Unconfirmed_users_cannot_publish_services_or_create_requests()
    {
        var categoryId = await CreateCategoryAsync();

        var (_, performer) = await RegisterStrictAsync("Performer");
        var blockedService = await TryCreateServiceAsync(performer.Token, categoryId);
        Assert.Equal(HttpStatusCode.Forbidden, blockedService.StatusCode);
        var error = await blockedService.ReadAsync<ApiError>();
        Assert.Equal("email_not_confirmed", error.Code);

        var (_, client) = await RegisterStrictAsync("Client");
        var blockedRequest = await _strict.CallAsync(HttpMethod.Post, "/api/requests", new
        {
            categoryId, title = "Уборка", description = "После ремонта", address = "Минск",
            contactName = "К", contactPhone = "+375291234567"
        }, client.Token);
        Assert.Equal(HttpStatusCode.Forbidden, blockedRequest.StatusCode);
        Assert.Equal("email_not_confirmed", (await blockedRequest.ReadAsync<ApiError>()).Code);
    }

    [Fact]
    public async Task Confirmation_link_unlocks_actions_and_works_only_once()
    {
        var categoryId = await CreateCategoryAsync();
        var (email, performer) = await RegisterStrictAsync("Performer");
        var token = TokenFromLastEmail(email);

        var confirmed = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var me = await _strict.CallAsync(HttpMethod.Get, "/api/auth/me", token: performer.Token);
        Assert.True((await me.ReadAsync<UserDto>()).EmailConfirmed);

        var created = await TryCreateServiceAsync(performer.Token, categoryId);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        // повторно по той же ссылке нельзя
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Unconfirmed_performer_page_and_portfolio_are_hidden_until_confirmed()
    {
        var (email, performer) = await RegisterStrictAsync("Performer");
        var id = performer.User.Id;

        Assert.Equal(HttpStatusCode.NotFound,
            (await _strict.CallAsync(HttpMethod.Get, $"/api/performers/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _strict.CallAsync(HttpMethod.Get, $"/api/performers/{id}/portfolio")).StatusCode);

        (await ConfirmAsync(TokenFromLastEmail(email))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK,
            (await _strict.CallAsync(HttpMethod.Get, $"/api/performers/{id}")).StatusCode);
    }

    [Fact]
    public async Task Wrong_confirmation_token_is_rejected()
    {
        var response = await ConfirmAsync(new string('a', 64));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Resend_is_limited_to_once_a_minute()
    {
        var (email, auth) = await RegisterStrictAsync();

        // письмо при регистрации только что ушло
        var tooSoon = await _strict.CallAsync(HttpMethod.Post, "/api/auth/resend-confirmation", token: auth.Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        Assert.Single(Emails.To(email));
    }

    [Fact]
    public async Task Resend_for_an_already_confirmed_user_sends_nothing()
    {
        var (email, auth) = await RegisterStrictAsync();
        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(TokenFromLastEmail(email))).StatusCode);

        var response = await _strict.CallAsync(HttpMethod.Post, "/api/auth/resend-confirmation", token: auth.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(Emails.To(email));
    }
}
