using FixHub.Api.Common;
using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

[ApiController]
[Route("api/admin/users")]
[Authorize(Roles = "Admin")]
public class AdminUsersController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ILogger<AdminUsersController> _logger;
    private readonly INotificationService _notifications;
    private readonly IAuditService _audit;
    private readonly IRealtimeNotifier _realtime;

    private int AdminId => int.Parse(User.FindFirst("sub")!.Value);

    public AdminUsersController(AppDbContext db, ILogger<AdminUsersController> logger,
        INotificationService notifications, IAuditService audit, IRealtimeNotifier realtime)
    {
        _db = db;
        _logger = logger;
        _notifications = notifications;
        _audit = audit;
        _realtime = realtime;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminUserDto>>> Search([FromQuery] AdminUserQuery query)
    {
        var q = _db.Users.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            q = q.Where(u => EF.Functions.ILike(u.Email, pattern) ||
                             EF.Functions.ILike(u.FullName, pattern));
        }

        if (query.Role != null)
            q = q.Where(u => u.Role == query.Role);

        if (query.IsBlocked != null)
            q = q.Where(u => u.IsBlocked == query.IsBlocked);

        if (query.IsVerified != null)
            q = q.Where(u => u.IsVerified == query.IsVerified);

        // удалённые по умолчанию не показываем; isDeleted=true открывает только их
        q = query.IsDeleted == true ? q.Where(u => u.IsDeleted) : q.Where(u => !u.IsDeleted);

        if (query.EmailConfirmed != null)
            q = q.Where(u => u.EmailConfirmed == query.EmailConfirmed);

        if (query.RegisteredWithinHours != null)
        {
            var since = DateTime.UtcNow.AddHours(-query.RegisteredWithinHours.Value);
            q = q.Where(u => u.CreatedAt >= since);
        }

        // очередь на проверку: мастер, не проверен, не заблокирован, проверку не отклоняли
        if (query.VerificationPending == true)
            q = q.Where(u => u.Role == UserRole.Performer && !u.IsVerified && !u.IsBlocked
                             && u.VerificationRejectedAt == null);

        if (query.HasDocuments != null)
        {
            q = query.HasDocuments == true
                ? q.Where(u => _db.VerificationDocuments.Any(d => d.UserId == u.Id))
                : q.Where(u => !_db.VerificationDocuments.Any(d => d.UserId == u.Id));
        }

        if (query.Suspicious == true)
        {
            q = q.Where(u => u.EmailLooksFake
                || _db.Complaints.Count(c => c.PerformerId == u.Id) >= SuspicionRules.ComplaintsLimit
                || (u.RegistrationIp != null
                    && _db.Users.Count(x => x.RegistrationIp == u.RegistrationIp) >= SuspicionRules.SameIpLimit));
        }

        var total = await q.CountAsync();

        var items = await q
            .OrderBy(u => u.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(u => new AdminUserDto
            {
                Id = u.Id,
                Email = u.Email,
                FullName = u.FullName,
                Phone = u.Phone,
                Role = u.Role.ToString(),
                IsBlocked = u.IsBlocked,
                IsVerified = u.IsVerified,
                DocumentsCount = _db.VerificationDocuments.Count(d => d.UserId == u.Id),
                CreatedAt = u.CreatedAt,
                EmailConfirmed = u.EmailConfirmed,
                VerificationRejectedAt = u.VerificationRejectedAt,
                IsDeleted = u.IsDeleted,
                DeletedAt = u.DeletedAt,
                DeleteReason = u.DeleteReason,
                EmailLooksFake = u.EmailLooksFake,
                ComplaintsCount = _db.Complaints.Count(c => c.PerformerId == u.Id),
                RegistrationsFromSameIp = u.RegistrationIp == null
                    ? 0
                    : _db.Users.Count(x => x.RegistrationIp == u.RegistrationIp)
            })
            .ToListAsync();

        foreach (var item in items)
            item.SuspicionReasons = SuspicionRules.Reasons(item.EmailLooksFake, item.ComplaintsCount, item.RegistrationsFromSameIp);

        return Ok(new PagedResult<AdminUserDto>
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)query.PageSize)
        });
    }

    // Тело необязательное: причину можно не указывать, тогда в журнале поле Details останется пустым
    [HttpPost("{id:int}/block")]
    public Task<ActionResult<AdminUserDto>> Block(int id, [FromBody] AdminReasonRequest? request = null) =>
        SetBlocked(id, true, request?.Reason);

    [HttpPost("{id:int}/unblock")]
    public Task<ActionResult<AdminUserDto>> Unblock(int id, [FromBody] AdminReasonRequest? request = null) =>
        SetBlocked(id, false, request?.Reason);

    private async Task<ActionResult<AdminUserDto>> SetBlocked(int id, bool blocked, string? reason)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            return NotFound(new { error = "Пользователь не найден" });

        if (user.Role == UserRole.Admin)
            return BadRequest(new { error = "Администратора заблокировать нельзя" });

        // удалённого пользователя разблокировкой не вернуть: сначала «Восстановить»
        if (!blocked && user.IsDeleted)
            return BadRequest(new { error = "Пользователь удалён. Сначала восстановите его" });

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        user.IsBlocked = blocked;
        _audit.Add(AdminId, blocked ? "user.block" : "user.unblock", "User", user.Id, user.FullName, reason);
        await _db.SaveChangesAsync();

        _logger.LogWarning("Администратор {AdminId} {Action} пользователя {UserId}",
            User.FindFirst("sub")?.Value,
            blocked ? "заблокировал" : "разблокировал",
            user.Id);

        return Ok(ToDto(user));
    }

    // Подтвердить мастера: рядом с его услугами появится отметка «Проверенный специалист»
    [HttpPost("{id:int}/verify")]
    public Task<ActionResult<AdminUserDto>> Verify(int id) => SetVerified(id, true);

    // Снять отметку
    [HttpPost("{id:int}/unverify")]
    public Task<ActionResult<AdminUserDto>> Unverify(int id) => SetVerified(id, false);

    private async Task<ActionResult<AdminUserDto>> SetVerified(int id, bool verified)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            return NotFound(new { error = "Пользователь не найден" });

        // отметка есть только у исполнителей
        if (user.Role != UserRole.Performer)
            return BadRequest(new { error = "Проверять можно только исполнителей" });

        if (user.IsVerified != verified)
        {
            user.IsVerified = verified;
            if (verified) user.VerificationRejectedAt = null;

            if (verified)
                _notifications.Add(user.Id, NotificationType.ProfileVerified,
                    "Администратор проверил ваш профиль: теперь у вас отметка «Проверенный мастер»");

            _audit.Add(AdminId, verified ? "user.verify" : "user.unverify", "User", user.Id, user.FullName);
            await _db.SaveChangesAsync();

            // колокольчик мастера обновится сразу, без перезагрузки страницы
            if (verified)
                await _realtime.NotificationsChangedAsync(user.Id);

            _logger.LogWarning("Администратор {AdminId} {Action} исполнителя {UserId}",
                User.FindFirst("sub")?.Value,
                verified ? "подтвердил" : "снял отметку проверки с",
                user.Id);
        }

        return Ok(ToDto(user));
    }

    // Отклонить проверку: мастер получает причину уведомлением и может загрузить документы заново
    [HttpPost("{id:int}/reject-verification")]
    public async Task<ActionResult<AdminUserDto>> RejectVerification(int id, [FromBody] AdminRejectVerificationRequest request)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            return NotFound(new { error = "Пользователь не найден" });

        if (user.Role != UserRole.Performer)
            return BadRequest(new { error = "Проверять можно только исполнителей" });

        if (user.IsVerified)
            return BadRequest(new { error = "Мастер уже проверен. Сначала снимите отметку" });

        var reason = request.Reason.Trim();
        user.VerificationRejectedAt = DateTime.UtcNow;

        _notifications.Add(user.Id, NotificationType.VerificationRejected,
            $"Проверка профиля отклонена: {reason}. Загрузите документы заново");
        _audit.Add(AdminId, "user.reject_verification", "User", user.Id, user.FullName, reason);
        await _db.SaveChangesAsync();

        await _realtime.NotificationsChangedAsync(user.Id);
        await _realtime.AdminChangedAsync();

        return Ok(ToDto(user));
    }

    // «Мягкое» удаление: вход закрыт, данные целы, удаление можно отменить
    [HttpDelete("{id:int}")]
    public async Task<ActionResult<AdminUserDto>> Delete(int id, [FromBody] AdminDeleteUserRequest request)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            return NotFound(new { error = "Пользователь не найден" });

        if (user.Role == UserRole.Admin)
            return BadRequest(new { error = "Администратора удалить нельзя" });

        if (!user.IsDeleted)
        {
            var reason = request.Reason.Trim();
            user.BlockedBeforeDelete = user.IsBlocked;
            user.IsBlocked = true;
            user.IsDeleted = true;
            user.DeletedAt = DateTime.UtcNow;
            user.DeleteReason = reason;
            user.TokenVersion++; // выданные раньше токены перестают работать

            _audit.Add(AdminId, "user.delete", "User", user.Id, user.FullName, reason);
            await _db.SaveChangesAsync();
            await _realtime.AdminChangedAsync();
        }

        return Ok(ToDto(user));
    }

    [HttpPost("{id:int}/restore")]
    public async Task<ActionResult<AdminUserDto>> Restore(int id)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null)
            return NotFound(new { error = "Пользователь не найден" });

        // обезличенный аккаунт (человек удалил себя сам) вернуть нельзя: имя, почта и документы стёрты
        if (user.IsDeleted && DeletedAccounts.IsAnonymized(user))
            return BadRequest(new { error = "Пользователь удалил аккаунт сам, данные стёрты. Восстановить его нельзя" });

        if (user.IsDeleted)
        {
            user.IsDeleted = false;
            user.DeletedAt = null;
            user.DeleteReason = null;
            user.IsBlocked = user.BlockedBeforeDelete;
            user.BlockedBeforeDelete = false;

            _audit.Add(AdminId, "user.restore", "User", user.Id, user.FullName);
            await _db.SaveChangesAsync();
            await _realtime.AdminChangedAsync();
        }

        return Ok(ToDto(user));
    }

    private AdminUserDto ToDto(User user)
    {
        var complaints = _db.Complaints.Count(c => c.PerformerId == user.Id);
        var sameIp = user.RegistrationIp == null ? 0 : _db.Users.Count(x => x.RegistrationIp == user.RegistrationIp);

        return new AdminUserDto
        {
            Id = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            Phone = user.Phone,
            Role = user.Role.ToString(),
            IsBlocked = user.IsBlocked,
            IsVerified = user.IsVerified,
            DocumentsCount = _db.VerificationDocuments.Count(d => d.UserId == user.Id),
            CreatedAt = user.CreatedAt,
            EmailConfirmed = user.EmailConfirmed,
            VerificationRejectedAt = user.VerificationRejectedAt,
            IsDeleted = user.IsDeleted,
            DeletedAt = user.DeletedAt,
            DeleteReason = user.DeleteReason,
            EmailLooksFake = user.EmailLooksFake,
            ComplaintsCount = complaints,
            RegistrationsFromSameIp = sameIp,
            SuspicionReasons = SuspicionRules.Reasons(user.EmailLooksFake, complaints, sameIp)
        };
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}