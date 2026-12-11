using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace FixHub.Api.Common;

// Лимиты по IP. Настройки (раздел "RateLimit"): Enabled, а для каждой политики PermitLimit и WindowMinutes
public static class RateLimits
{
    // У каждого действия свой счётчик: за общим NAT (офис, общежитие) вход одних людей не должен
    // исчерпывать лимит на сброс пароля или подтверждение почты у других
    public const string Register = "register";
    public const string Upload = "upload";
    public const string Login = "login";
    public const string Google = "google";
    public const string ForgotPassword = "forgot-password";
    public const string ResetPassword = "reset-password";
    public const string ConfirmEmail = "confirm-email";
    public const string ResendConfirmation = "resend-confirmation";

    public static IServiceCollection AddAppRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddRateLimiter(options =>
        {
            AddPolicy(options, Register, permits: 10, minutes: 10);
            AddPolicy(options, Upload, permits: 30, minutes: 10);
            AddPolicy(options, Login, permits: 30, minutes: 10);
            AddPolicy(options, Google, permits: 30, minutes: 10);
            AddPolicy(options, ForgotPassword, permits: 5, minutes: 10);
            AddPolicy(options, ResetPassword, permits: 15, minutes: 10);
            AddPolicy(options, ConfirmEmail, permits: 15, minutes: 10);
            // повторное письмо просит вошедший пользователь: считаем по нему, а не по общему адресу
            AddPolicy(options, ResendConfirmation, permits: 5, minutes: 10, perUser: true);

            options.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();

                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await http.Response.WriteAsJsonAsync(new ApiError
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Error = "Слишком много запросов. Повторите позже",
                    TraceId = http.TraceIdentifier
                }, ct);
            };
        });
    }

    private static void AddPolicy(RateLimiterOptions options, string name, int permits, int minutes, bool perUser = false)
    {
        options.AddPolicy(name, http =>
        {
            var config = http.RequestServices.GetRequiredService<IConfiguration>();
            if (!config.GetValue("RateLimit:Enabled", true))
                return RateLimitPartition.GetNoLimiter("off");

            var key = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (perUser && http.User.FindFirst("sub")?.Value is { } userId)
                key = $"user:{userId}";

            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = config.GetValue($"RateLimit:{name}:PermitLimit", permits),
                Window = TimeSpan.FromMinutes(config.GetValue($"RateLimit:{name}:WindowMinutes", minutes)),
                QueueLimit = 0
            });
        });
    }

    // Proxy:TrustedNetwork, например "172.16.0.0/12": заголовку X-Forwarded-For верим только от адресов из этой сети.
    // Пусто (по умолчанию): заголовок не читается
    public static void UseTrustedProxy(this WebApplication app)
    {
        var network = app.Configuration["Proxy:TrustedNetwork"];
        if (string.IsNullOrWhiteSpace(network))
            return;

        var parts = network.Split('/');
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
        };
        options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(
            IPAddress.Parse(parts[0]), int.Parse(parts[1])));

        app.UseForwardedHeaders(options);
    }
}
