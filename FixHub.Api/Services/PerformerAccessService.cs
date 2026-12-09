using System.Linq.Expressions;
using FixHub.Api.Data;
using FixHub.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Services;

// Три ступени мастера:
// Setup    : не пройдены шаги чек-листа (почта, профиль, услуга, документы): работать с заказами и заявками нельзя
// Limited  : все шаги кроме проверки администратором пройдены: работает, но с лимитами (см. PerformerLimits)
// Verified : проверен администратором: лимитов нет
public enum PerformerStage
{
    Setup = 0,
    Limited = 1,
    Verified = 2
}

public record PerformerChecklist(bool Email, bool Profile, bool Service, bool Documents, bool AdminVerified)
{
    public bool SetupDone => Email && Profile && Service && Documents;

    public PerformerStage Stage =>
        AdminVerified ? PerformerStage.Verified
        : SetupDone ? PerformerStage.Limited
        : PerformerStage.Setup;
}

public class PerformerAccessService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;

    public PerformerAccessService(AppDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    // Auth:RequirePerformerSetup = false: чек-лист не требуется, все непроверенные мастера сразу на ступени Limited
    // (удобно для разработки и тестов других разделов)
    public bool Required => _config.GetValue("Auth:RequirePerformerSetup", true);

    // Какие услуги доступны клиенту сейчас (см. ServiceProjection.IsVisible)
    public Expression<Func<Service, bool>> VisibleServices => ServiceProjection.IsVisible(_db, Required);

    // Из переданных услуг оставляет те, что доступны клиенту
    public async Task<HashSet<int>> VisibleServiceIdsAsync(IEnumerable<int> serviceIds)
    {
        var ids = serviceIds.Distinct().ToList();
        var visible = await _db.Services
            .AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Where(VisibleServices)
            .Select(s => s.Id)
            .ToListAsync();

        return visible.ToHashSet();
    }

    public async Task<PerformerChecklist> GetChecklistAsync(int userId)
    {
        var u = await _db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { x.EmailConfirmed, x.IsVerified, x.Phone, x.Bio, x.Specialization, x.City })
            .FirstOrDefaultAsync();

        if (u == null)
            return new PerformerChecklist(false, false, false, false, false);

        // скрытая услуга тоже считается: мастер не должен терять доступ, просто скрыв последнюю
        var hasService = await _db.Services.AnyAsync(s => s.PerformerId == userId);
        var hasDocuments = await _db.VerificationDocuments.AnyAsync(d => d.UserId == userId);

        return new PerformerChecklist(
            Email: u.EmailConfirmed,
            Profile: Filled(u.Phone) && Filled(u.Bio) && Filled(u.Specialization) && Filled(u.City),
            Service: hasService,
            // проверенному мастеру документы уже не нужны
            Documents: hasDocuments || u.IsVerified,
            AdminVerified: u.IsVerified);
    }

    public async Task<PerformerStage> GetStageAsync(int userId)
    {
        if (!Required)
        {
            var verified = await _db.Users.Where(u => u.Id == userId).Select(u => u.IsVerified).FirstOrDefaultAsync();
            return verified ? PerformerStage.Verified : PerformerStage.Limited;
        }

        return (await GetChecklistAsync(userId)).Stage;
    }

    private static bool Filled(string? value) => !string.IsNullOrWhiteSpace(value);
}
