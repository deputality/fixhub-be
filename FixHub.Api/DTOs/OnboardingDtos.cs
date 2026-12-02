namespace FixHub.Api.DTOs;

// Пошаговый старт мастера: что уже сделано, что осталось. Тексты и ссылки на шаги хранит фронтенд
public class OnboardingStepDto
{
    // email, profile, service, documents, verified
    public string Key { get; set; } = null!;
    public bool Done { get; set; }
}

public class PerformerOnboardingDto
{
    public int Percent { get; set; }
    public bool IsVerified { get; set; }
    public bool Completed { get; set; }

    // Setup: работать нельзя, Limited: можно с лимитами, Verified: без лимитов
    public string Stage { get; set; } = "Setup";
    public List<OnboardingStepDto> Steps { get; set; } = new();
}
