using FixHub.Api.DTOs;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixHub.Api.Controllers;

// Чек-лист для нового мастера: подтвердить почту, заполнить профиль, добавить услугу, загрузить документы, пройти проверку.
// Первые четыре шага открывают работу с лимитами, проверка администратором снимает лимиты
[ApiController]
[Route("api/performer/onboarding")]
[Authorize(Roles = "Performer")]
public class PerformerOnboardingController : ControllerBase
{
    private readonly PerformerAccessService _access;

    public PerformerOnboardingController(PerformerAccessService access)
    {
        _access = access;
    }

    private int CurrentUserId => int.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<ActionResult<PerformerOnboardingDto>> Get()
    {
        var userId = CurrentUserId;
        var list = await _access.GetChecklistAsync(userId);

        var steps = new List<OnboardingStepDto>
        {
            new() { Key = "email", Done = list.Email },
            new() { Key = "profile", Done = list.Profile },
            new() { Key = "service", Done = list.Service },
            new() { Key = "documents", Done = list.Documents },
            new() { Key = "verified", Done = list.AdminVerified }
        };

        var done = steps.Count(s => s.Done);
        return Ok(new PerformerOnboardingDto
        {
            Steps = steps,
            Percent = done * 100 / steps.Count,
            IsVerified = list.AdminVerified,
            Completed = done == steps.Count,
            Stage = (await _access.GetStageAsync(userId)).ToString()
        });
    }
}
