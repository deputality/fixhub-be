using FixHub.Api.Data;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Common;

// Вешается на действия, которые создают заказы и публикуют контент: до подтверждения почты они закрыты.
// Просмотр каталога, корзина, профиль и вход работают как обычно.
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public class RequireConfirmedEmailAttribute : Attribute, IAsyncActionFilter
{
    public const string Code = "email_not_confirmed";
    public const string Message = "Подтвердите почту, чтобы выполнить это действие. Письмо со ссылкой отправлено при регистрации, его можно запросить ещё раз";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;

        if (services.GetRequiredService<EmailConfirmationService>().Required
            && int.TryParse(context.HttpContext.User.FindFirst("sub")?.Value, out var userId))
        {
            var confirmed = await services.GetRequiredService<AppDbContext>().Users
                .Where(u => u.Id == userId)
                .Select(u => u.EmailConfirmed)
                .FirstOrDefaultAsync();

            if (!confirmed)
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
