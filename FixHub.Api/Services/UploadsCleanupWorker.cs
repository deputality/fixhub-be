using FixHub.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Services;

// Удаляет загруженные фото, на которые нет ссылок в базе: человек загрузил файл и не сохранил форму,
// заменил аватар, удалил услугу или аккаунт. Выключено по умолчанию, включается в настройке UploadsCleanup:Enabled.
// Файлы младше UploadsCleanup:MinAgeHours (по умолчанию 24 часа) не трогаются: их могли только что загрузить
// и ещё не успели привязать к услуге, отзыву или работе в портфолио.
public class UploadsCleanupWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<UploadsCleanupWorker> _logger;

    public UploadsCleanupWorker(
        IServiceScopeFactory scopes, IConfiguration config, IWebHostEnvironment env, ILogger<UploadsCleanupWorker> logger)
    {
        _scopes = scopes;
        _config = config;
        _env = env;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_config.GetValue<bool>("UploadsCleanup:Enabled"))
                    await RunOnce(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Не удалось очистить неиспользуемые загрузки");
            }

            var minutes = Math.Max(10, _config.GetValue("UploadsCleanup:IntervalMinutes", 360));
            await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken).ContinueWith(_ => { });
        }
    }

    // Возвращает, сколько файлов удалено
    public async Task<int> RunOnce(CancellationToken ct)
    {
        var directory = Path.Combine(_env.ContentRootPath, "uploads");
        if (!Directory.Exists(directory))
            return 0;

        var minAge = TimeSpan.FromHours(Math.Max(1, _config.GetValue("UploadsCleanup:MinAgeHours", 24)));
        var cutoff = DateTime.UtcNow - minAge;

        var candidates = Directory.EnumerateFiles(directory)
            .Where(f => File.GetLastWriteTimeUtc(f) < cutoff)
            .ToList();
        if (candidates.Count == 0)
            return 0;

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Все места, где хранятся адреса вида /uploads/имя.jpg. Удалённые «мягко» записи остаются в базе,
        // поэтому их файлы тоже считаются используемыми
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Collect(IEnumerable<string?> urls)
        {
            foreach (var url in urls)
            {
                if (string.IsNullOrWhiteSpace(url)) continue;
                used.Add(url[(url.LastIndexOf('/') + 1)..]);
            }
        }

        Collect(await db.Services.AsNoTracking().Select(x => x.PhotoUrl).ToListAsync(ct));
        Collect(await db.Users.AsNoTracking().Select(x => x.AvatarUrl).ToListAsync(ct));
        Collect(await db.PortfolioItems.AsNoTracking().Select(x => x.BeforeUrl).ToListAsync(ct));
        Collect(await db.PortfolioItems.AsNoTracking().Select(x => (string?)x.AfterUrl).ToListAsync(ct));
        Collect(await db.PortfolioPhotos.AsNoTracking().Select(x => (string?)x.Url).ToListAsync(ct));
        Collect(await db.ReviewPhotos.AsNoTracking().Select(x => (string?)x.Url).ToListAsync(ct));

        var removed = 0;
        foreach (var file in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (used.Contains(Path.GetFileName(file)))
                continue;

            try
            {
                File.Delete(file);
                removed++;
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Не удалось удалить файл {File}", Path.GetFileName(file));
            }
        }

        if (removed > 0)
            _logger.LogInformation("Удалено неиспользуемых загрузок: {Count}", removed);

        return removed;
    }
}
