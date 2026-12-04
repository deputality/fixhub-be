using FixHub.Api.Data;
using FixHub.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Services;

// Автоматические правила чистки. По умолчанию выключены: включаются в настройках AutoRules:Enabled.
//  1. Почта не подтверждена дольше N дней: аккаунт «мягко» удаляется (его можно восстановить в админке).
//  2. Мастер без документов дольше N дней: один раз приходит напоминание.
// В журнал пишется от имени первого администратора, а в details стоит пометка «Автоматически».
public class UserCleanupWorker : BackgroundService
{
    private const int BatchSize = 200;

    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _config;
    private readonly ILogger<UserCleanupWorker> _logger;

    public UserCleanupWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<UserCleanupWorker> logger)
    {
        _scopes = scopes;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_config.GetValue<bool>("AutoRules:Enabled"))
                    await RunOnce(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Не удалось выполнить автоматические правила чистки");
            }

            var minutes = Math.Max(5, _config.GetValue("AutoRules:IntervalMinutes", 60));
            await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken).ContinueWith(_ => { });
        }
    }

    public async Task RunOnce(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditService>();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var adminId = await db.Users
            .Where(u => u.Role == UserRole.Admin)
            .OrderBy(u => u.Id)
            .Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(ct);
        if (adminId == null) return;

        var now = DateTime.UtcNow;

        // 1. неподтверждённая почта
        var unconfirmedDays = _config.GetValue("AutoRules:UnconfirmedEmailDays", 7);
        if (unconfirmedDays > 0)
        {
            var cutoff = now.AddDays(-unconfirmedDays);
            var stale = await db.Users
                .Where(u => u.Role != UserRole.Admin && !u.IsDeleted
                    && !u.EmailConfirmed && u.CreatedAt < cutoff
                    // тех, у кого есть заказы, автоматически не трогаем
                    && !db.Orders.Any(o => o.ClientId == u.Id || o.PerformerId == u.Id))
                .OrderBy(u => u.Id)
                .Take(BatchSize)
                .ToListAsync(ct);

            foreach (var user in stale)
            {
                var reason = $"Автоматически: почта не подтверждена {unconfirmedDays} дн.";
                user.BlockedBeforeDelete = user.IsBlocked;
                user.IsBlocked = true;
                user.IsDeleted = true;
                user.DeletedAt = now;
                user.DeleteReason = reason;
                audit.Add(adminId.Value, "user.delete", "User", user.Id, user.FullName, reason);
            }

            if (stale.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                _logger.LogWarning("Автоматически удалено аккаунтов с неподтверждённой почтой: {Count}", stale.Count);
            }
        }

        // 2. мастер без документов
        var reminderDays = _config.GetValue("AutoRules:NoDocumentsReminderDays", 14);
        if (reminderDays > 0)
        {
            var cutoff = now.AddDays(-reminderDays);
            var performers = await db.Users
                .Where(u => u.Role == UserRole.Performer && !u.IsDeleted && !u.IsBlocked && !u.IsVerified
                    && u.DocsReminderSentAt == null && u.CreatedAt < cutoff
                    && !db.VerificationDocuments.Any(d => d.UserId == u.Id))
                .OrderBy(u => u.Id)
                .Take(BatchSize)
                .ToListAsync(ct);

            foreach (var user in performers)
            {
                notifications.Add(user.Id, NotificationType.VerificationReminder,
                    "Загрузите документы в профиле: после проверки у вас появится отметка «Проверенный мастер» и больше возможностей");
                user.DocsReminderSentAt = now;
            }

            if (performers.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                _logger.LogInformation("Отправлено напоминаний мастерам без документов: {Count}", performers.Count);
            }
        }
    }
}
