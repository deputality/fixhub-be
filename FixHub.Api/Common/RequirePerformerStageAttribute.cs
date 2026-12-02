using FixHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FixHub.Api.Common;

// Закрывает действия мастера, пока он не прошёл чек-лист (почта, профиль, услуга, документы).
// На клиентов и администратора не действует. Лимиты уже прошедшего чек-лист мастера проверяют сами контроллеры.
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public class RequirePerformerStageAttribute : Attribute, IAsyncActionFilter
{
    public const string Code = "performer_setup_incomplete";
    public const string Message = "Сначала завершите настройку: подтвердите почту, заполните профиль, добавьте услугу и загрузите документы";

    private readonly PerformerStage _minimum;

    public RequirePerformerStageAttribute(PerformerStage minimum = PerformerStage.Limited)
    {
        _minimum = minimum;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;

        if (user.IsInRole("Performer") && int.TryParse(user.FindFirst("sub")?.Value, out var userId))
        {
            var access = context.HttpContext.RequestServices.GetRequiredService<PerformerAccessService>();
            if (await access.GetStageAsync(userId) < _minimum)
            {
                context.Result = new ObjectResult(new { error = Message, code = Code })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
                return;
            }
        }

        await next();
    }
}
