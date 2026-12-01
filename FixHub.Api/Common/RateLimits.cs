using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace FixHub.Api.Common;

// Лимиты по IP. Настройки (раздел "RateLimit"): Enabled, а для каждой политики PermitLimit и WindowMinutes
public static class RateLimits
{
    public const string Register = "register";
    public const string Mail = "mail";
    public const string Upload = "upload";

    public static IServiceCollection AddAppRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddRateLimiter(options =>
        {
            AddPolicy(options, Register, permits: 10, minutes: 10);
            AddPolicy(options, Mail, permits: 5, minutes: 10);
            AddPolicy(options, Upload, permits: 30, minutes: 10);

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

    private static void AddPolicy(RateLimiterOptions options, string name, int permits, int minutes)
    {
        options.AddPolicy(name, http =>
        {
            var config = http.RequestServices.GetRequiredService<IConfiguration>();
            if (!config.GetValue("RateLimit:Enabled", true))
                return RateLimitPartition.GetNoLimiter("off");

            var ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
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
