using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using FixHub.Api.Common;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

// Три ступени мастера: Setup (чек-лист не пройден, работать нельзя), Limited (пройден, но с лимитами),
// Verified (проверен администратором, без лимитов)
[Collection("api")]
public class PerformerStagesTests : IntegrationTestBase
{
    private static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };

    // приложение, где чек-лист мастера включён
    private readonly HttpClient _setup;

    public PerformerStagesTests(ApiFixture fixture) : base(fixture)
    {
        _setup = fixture.CreateSetupClient();
    }

    private async Task<(string Email, string Token)> RegisterPerformerAsync()
    {
        var email = UniqueEmail("performer");
        var response = await _setup.CallAsync(HttpMethod.Post, "/api/auth/register", new
        {
            email, password = Password, fullName = "Мастер Иван", role = "Performer"
        });
        response.EnsureSuccessStatusCode();
        return (email, (await response.ReadAsync<AuthResponse>()).Token);
    }

    private async Task<string> StageAsync(string token) =>
        (await (await _setup.CallAsync(HttpMethod.Get, "/api/performer/onboarding", token: token))
            .ReadAsync<PerformerOnboardingDto>()).Stage;

    private Task<HttpResponseMessage> SaveScheduleAsync(string token) =>
        _setup.CallAsync(HttpMethod.Put, "/api/performer/schedule", new { days = Array.Empty<object>() }, token);

    private Task<HttpResponseMessage> AddPortfolioAsync(string token) =>
        _setup.CallAsync(HttpMethod.Post, "/api/performer/portfolio", new
        {
            title = "Работа", afterUrl = "/uploads/a.jpg"
        }, token);

    private async Task UploadDocumentAsync(string token)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(PngBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", "passport.png");
        content.Add(new StringContent("Passport"), "kind");

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/performer/verification/documents") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await _setup.SendAsync(request)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Performer_is_locked_until_checklist_is_done_then_limited_then_verified()
    {
        var categoryId = await CreateCategoryAsync();
        var (email, performer) = await RegisterPerformerAsync();

        // 1. только что зарегистрировался: работать нельзя
        Assert.Equal("Setup", await StageAsync(performer));
        var locked = await SaveScheduleAsync(performer);
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        Assert.Contains(RequirePerformerStageAttribute.Code, await locked.Content.ReadAsStringAsync());

        // 2. почта, профиль и услуга есть, документов нет: всё ещё нельзя
        var token = Regex.Match(Emails.To(email).Last().Body, @"/confirm-email\?token=([0-9a-f]+)").Groups[1].Value;
        (await _setup.CallAsync(HttpMethod.Post, "/api/auth/confirm-email", new { token })).EnsureSuccessStatusCode();
        (await _setup.CallAsync(HttpMethod.Put, "/api/profile", new
        {
            fullName = "Мастер Иван", phone = "+375291234567", bio = "Ремонтирую технику",
            specialization = "Электрик", city = "Минск"
        }, performer)).EnsureSuccessStatusCode();
        (await _setup.CallAsync(HttpMethod.Post, "/api/performer/services", new
        {
            categoryId, title = UniqueTitle(), description = "Описание", price = 50, unit = "Hour"
        }, performer)).EnsureSuccessStatusCode();

        Assert.Equal("Setup", await StageAsync(performer));
        Assert.Equal(HttpStatusCode.Forbidden, (await AddPortfolioAsync(performer)).StatusCode);

        // 3. документы загружены: можно, но с лимитами непроверенного мастера
        await UploadDocumentAsync(performer);
        Assert.Equal("Limited", await StageAsync(performer));
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await AddPortfolioAsync(performer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AddPortfolioAsync(performer)).StatusCode);

        // 4. проверил администратор: лимиты сняты
        var me = await (await _setup.CallAsync(HttpMethod.Get, "/api/auth/me", token: performer)).ReadAsync<UserDto>();
        await VerifyPerformerAsync(me.Id);
        Assert.Equal("Verified", await StageAsync(performer));
        Assert.Equal(HttpStatusCode.OK, (await AddPortfolioAsync(performer)).StatusCode);
    }

    [Fact]
    public async Task Stage_does_not_affect_clients()
    {
        var (client, _) = await RegisterAsync("Client");

        // клиентский эндпоинт без фильтра мастера по-прежнему отвечает
        var orders = await Client.CallAsync(HttpMethod.Get, "/api/orders/my", token: client);
        Assert.Equal(HttpStatusCode.OK, orders.StatusCode);
    }
}
