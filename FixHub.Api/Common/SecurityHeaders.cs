namespace FixHub.Api.Common;

// Заголовки безопасности для всех ответов API и раздачи /uploads.
// Уже выставленные в контроллере значения не перезаписываются
public static class SecurityHeaders
{
    public static void UseSecurityHeaders(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                // браузер не должен «угадывать» тип файла: загруженная картинка не станет HTML или скриптом
                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
                // страницы API и превью (/share) нельзя встраивать в чужой iframe
                headers.TryAdd("X-Frame-Options", "DENY");
                // даже если в ответ API или в загруженный файл попадёт чужая разметка, скрипты из неё не выполнятся.
                // Swagger и страницы /share под это правило не попадают
                var path = context.Request.Path;
                if (path.StartsWithSegments("/api") || path.StartsWithSegments("/uploads"))
                    headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'");

                return Task.CompletedTask;
            });

            await next();
        });
    }
}
