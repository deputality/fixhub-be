using System.Text;
using FixHub.Api.Common;
using FixHub.Api.Data;
using FixHub.Api.Models;
using FixHub.Api.Hubs;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using Serilog.Events;

// Временный логгер: ловит ошибки, возникшие до загрузки настроек
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Логи: настройки берутся из раздела "Serilog" в appsettings.json
    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    // База данных
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

    // Часовой пояс расписания мастеров: смещение от UTC в часах (по умолчанию +3, Минск)
    ScheduleRules.UtcOffset = TimeSpan.FromHours(builder.Configuration.GetValue("Schedule:UtcOffsetHours", 3.0));

    // Контроллеры, единый формат ошибок и Swagger
    builder.Services.AddControllers(options => options.Filters.Add<ApiErrorResultFilter>())
        .AddJsonOptions(o =>
            o.JsonSerializerOptions.Converters.Add(
                new System.Text.Json.Serialization.JsonStringEnumConverter()));
    builder.Services.AddEndpointsApiExplorer();

    builder.Services.AddSwaggerGen(options =>
    {
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Вставь JWT-токен (без слова Bearer)"
        });

        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                },
                Array.Empty<string>()
            }
        });
    });

    // JWT-аутентификация
    var jwtKey = builder.Configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("Jwt:Key не задан в настройках");

    // Вне разработки не запускаемся с ключом из репозитория: зная его, можно подделать токен любого пользователя
    if (!builder.Environment.IsDevelopment())
        DefaultSecrets.CheckJwtKey(jwtKey);

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = builder.Configuration["Jwt:Issuer"],
                ValidateAudience = true,
                ValidAudience = builder.Configuration["Jwt:Audience"],
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
                NameClaimType = "sub",
                RoleClaimType = "role"
            };

            options.Events = new JwtBearerEvents
            {
                // Браузер не умеет добавлять заголовки при открытии WebSocket, поэтому для чата
                // токен приходит в адресе (?access_token=...). Принимаем его только для /hubs
                OnMessageReceived = ctx =>
                {
                    var token = ctx.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        ctx.Token = token;

                    return Task.CompletedTask;
                },

                OnTokenValidated = async ctx =>
                {
                    var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();

                    if (!int.TryParse(ctx.Principal?.FindFirst("sub")?.Value, out var userId))
                    {
                        ctx.Fail("Некорректный токен");
                        return;
                    }

                    var account = await db.Users
                        .AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => new { u.IsBlocked, u.TokenVersion })
                        .FirstOrDefaultAsync();

                    // null: пользователя нет
                    if (account == null || account.IsBlocked)
                    {
                        ctx.Fail("Пользователь заблокирован или не найден");
                        return;
                    }

                    // токены, выданные до появления версии, считаются версией 0
                    if ((ctx.Principal?.FindFirst("ver")?.Value ?? "0") != account.TokenVersion.ToString())
                        ctx.Fail("Сессия завершена, войдите снова");
                }
            };
        });

    builder.Services.AddAuthorization();

    // Ограничение частоты запросов по IP: регистрация, письма, загрузка файлов
    builder.Services.AddAppRateLimits(builder.Configuration);

    // WebSocket-чат (SignalR): сообщения, «прочитано», «печатает» и значки приходят без опроса сервера
    builder.Services.AddSignalR();

    // CORS: нужен, когда фронтенд открыт с другого адреса, чем API (в разработке запросы идут через прокси Vite).
    // Разрешённые адреса задаются в Cors:AllowedOrigins, по умолчанию разрешён только App:BaseUrl
    var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
    if (corsOrigins is not { Length: > 0 })
        corsOrigins = new[] { (builder.Configuration["App:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/') };

    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

    // Свои сервисы
    builder.Services.AddHttpClient();
    builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
    builder.Services.AddScoped<ITokenService, TokenService>();
    builder.Services.AddScoped<INotificationService, NotificationService>();
    builder.Services.AddScoped<IRealtimeNotifier, RealtimeNotifier>();
    builder.Services.AddScoped<IAuditService, AuditService>();
    builder.Services.AddScoped<IChatService, ChatService>();
    builder.Services.AddScoped<EmailConfirmationService>();
    builder.Services.AddScoped<PerformerAccessService>();
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
    builder.Services.AddSingleton<ILoginThrottle, LoginThrottle>();
    builder.Services.AddHostedService<EmailNotificationWorker>();
    builder.Services.AddHostedService<UserCleanupWorker>();
    builder.Services.AddHostedService<UploadsCleanupWorker>();

    var app = builder.Build();

    // Настоящий IP клиента за прокси (иначе лимиты будут общими на всех). Должно идти первым
    app.UseTrustedProxy();

    // HSTS: браузер запомнит, что сайт открывается только по HTTPS (отдаётся только на HTTPS-запросы)
    if (!app.Environment.IsDevelopment())
        app.UseHsts();

    app.UseSecurityHeaders();

    // Одна строка в логе на каждый запрос (метод, адрес, код ответа, время)
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = (httpContext, elapsed, ex) =>
            ex != null || httpContext.Response.StatusCode >= 500
                ? LogEventLevel.Error
                : httpContext.Request.Path.StartsWithSegments("/swagger")
                  || httpContext.Request.Path.StartsWithSegments("/health")
                    ? LogEventLevel.Verbose
                    : LogEventLevel.Information;
    });

    // Перехват необработанных исключений: клиенту 500 в едином формате, в лог полная причина
    app.UseMiddleware<ExceptionHandlingMiddleware>();

    // Ответы без тела (401, 403, 404 для несуществующего адреса) тоже в едином формате
    app.UseStatusCodePages(async statusContext =>
    {
        var http = statusContext.HttpContext;
        var status = http.Response.StatusCode;

        await http.Response.WriteAsJsonAsync(new ApiError
        {
            Status = status,
            Error = ApiErrors.DefaultMessage(status),
            TraceId = http.TraceIdentifier
        });
    });

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }

    app.UseHttpsRedirection();

    // Загруженные фото услуг отдаются по адресу /uploads/...
    var uploadsPath = Path.Combine(app.Environment.ContentRootPath, "uploads");
    Directory.CreateDirectory(uploadsPath);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadsPath),
        RequestPath = "/uploads"
    });

    app.UseCors();

    app.UseAuthentication();
    app.UseAuthorization();
    app.UseRateLimiter();

    app.MapControllers();

    // Адрес для WebSocket-подключения чата; соединение закрывается, когда истекает токен
    app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true);

    // Проверка «приложение живо и база отвечает»: для Docker healthcheck и ручной проверки (http://localhost:8080/health)
    app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
    {
        try
        {
            return await db.Database.CanConnectAsync(ct)
                ? Results.Ok(new { status = "ok" })
                : Results.Json(new { status = "unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception)
        {
            return Results.Json(new { status = "unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }).AllowAnonymous();

    // Создание администратора при первом запуске
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (builder.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
            db.Database.Migrate();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        if (!db.Users.Any(u => u.Role == UserRole.Admin))
        {
            if (!app.Environment.IsDevelopment())
                DefaultSecrets.CheckAdminPassword(builder.Configuration["Admin:Password"]);

            var admin = new User
            {
                Email = builder.Configuration["Admin:Email"]!.ToLowerInvariant(),
                FullName = "Администратор",
                Role = UserRole.Admin,
                EmailConfirmed = true
            };
            admin.PasswordHash = hasher.HashPassword(admin, builder.Configuration["Admin:Password"]!);
            db.Users.Add(admin);
            db.SaveChanges();

            app.Logger.LogInformation("Создан администратор по умолчанию");
        }
    }

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    // HostAbortedException штатно бросает dotnet ef, его в лог не пишем
    Log.Fatal(ex, "Приложение аварийно завершилось");
}
finally
{
    Log.CloseAndFlush();
}
public partial class Program { }