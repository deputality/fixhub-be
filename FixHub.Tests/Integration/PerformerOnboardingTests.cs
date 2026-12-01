using System.Net;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

// Пошаговый старт мастера: список шагов и процент готовности
[Collection("api")]
public class PerformerOnboardingTests : IntegrationTestBase
{
    public PerformerOnboardingTests(ApiFixture fixture) : base(fixture)
    {
    }

    private async Task<PerformerOnboardingDto> GetOnboardingAsync(string token)
    {
        var response = await Client.CallAsync(HttpMethod.Get, "/api/performer/onboarding", token: token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<PerformerOnboardingDto>();
    }

    private static bool Done(PerformerOnboardingDto dto, string key) => dto.Steps.Single(s => s.Key == key).Done;

    [Fact]
    public async Task New_performer_has_only_the_email_step_done()
    {
        var (performer, _) = await RegisterAsync("Performer");

        var onboarding = await GetOnboardingAsync(performer);

        Assert.Equal(5, onboarding.Steps.Count);
        Assert.True(Done(onboarding, "email"));
        Assert.False(Done(onboarding, "profile"));
        Assert.False(Done(onboarding, "service"));
        Assert.False(Done(onboarding, "documents"));
        Assert.False(Done(onboarding, "verified"));
        Assert.Equal(20, onboarding.Percent);
        Assert.False(onboarding.Completed);
    }

    [Fact]
    public async Task Steps_complete_as_the_performer_fills_profile_adds_service_and_gets_verified()
    {
        var categoryId = await CreateCategoryAsync();
        var (performer, performerId) = await RegisterAsync("Performer");

        var profile = await Client.CallAsync(HttpMethod.Put, "/api/profile", new
        {
            fullName = "Мастер Иван",
            phone = "+375291234567",
            bio = "Ремонтирую технику",
            specialization = "Электрик",
            city = "Минск"
        }, performer);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        await CreateServiceAsync(performer, categoryId);

        var middle = await GetOnboardingAsync(performer);
        Assert.True(Done(middle, "profile"));
        Assert.True(Done(middle, "service"));
        Assert.False(Done(middle, "verified"));
        Assert.Equal(60, middle.Percent);

        await VerifyPerformerAsync(performerId);

        var finished = await GetOnboardingAsync(performer);
        Assert.True(Done(finished, "documents"));
        Assert.True(Done(finished, "verified"));
        Assert.Equal(100, finished.Percent);
        Assert.True(finished.Completed);
        Assert.True(finished.IsVerified);
    }

    [Fact]
    public async Task Onboarding_is_for_performers_only()
    {
        var (client, _) = await RegisterAsync("Client");

        var response = await Client.CallAsync(HttpMethod.Get, "/api/performer/onboarding", token: client);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
