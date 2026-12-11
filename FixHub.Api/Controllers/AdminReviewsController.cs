using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

[ApiController]
[Route("api/admin/reviews")]
[Authorize(Roles = "Admin")]
public class AdminReviewsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ILogger<AdminReviewsController> _logger;
    private readonly IAuditService _audit;
    private readonly INotificationService _notifications;
    private readonly IRealtimeNotifier _realtime;

    public AdminReviewsController(AppDbContext db, ILogger<AdminReviewsController> logger, IAuditService audit,
        INotificationService notifications, IRealtimeNotifier realtime)
    {
        _db = db;
        _logger = logger;
        _audit = audit;
        _notifications = notifications;
        _realtime = realtime;
    }

    private int AdminId => int.Parse(User.FindFirst("sub")!.Value);

    // Все отзывы, включая скрытые; можно отфильтровать по признаку «скрыт»
    [HttpGet]
    public async Task<ActionResult<PagedResult<ReviewDto>>> Search([FromQuery] AdminReviewQuery query)
    {
        var q = _db.Reviews.AsNoTracking().AsQueryable();

        if (query.IsHidden != null)
            q = q.Where(r => r.IsHidden == query.IsHidden);

        var total = await q.CountAsync();

        var items = await q
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(ReviewProjection.ToDto)
            .ToListAsync();

        return Ok(new PagedResult<ReviewDto>
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)query.PageSize)
        });
    }

    [HttpPost("{id:int}/hide")]
    public Task<ActionResult<ReviewDto>> Hide(int id) => SetHidden(id, true);

    [HttpPost("{id:int}/show")]
    public Task<ActionResult<ReviewDto>> Show(int id) => SetHidden(id, false);

    // Удалить отзыв насовсем (фото удаляются вместе с ним). Клиент получит уведомление с причиной
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromBody] AdminRequiredReasonRequest request)
    {
        var review = await _db.Reviews.Include(r => r.Photos).FirstOrDefaultAsync(r => r.Id == id);
        if (review == null)
            return NotFound(new { error = "Отзыв не найден" });

        var reason = request.Reason.Trim();

        // уведомления об этом отзыве больше никуда не ведут
        var stale = await _db.Notifications.Where(n => n.ReviewId == id).ToListAsync();
        _db.Notifications.RemoveRange(stale);

        // открытые жалобы на этот отзыв закрываем: предмет жалобы удалён
        var complaints = await _db.Complaints
            .Where(c => c.ReviewId == id && c.Status == ComplaintStatus.New)
            .ToListAsync();
        foreach (var c in complaints)
        {
            c.Status = ComplaintStatus.Resolved;
            c.ResolvedAt = DateTime.UtcNow;
            c.ResolvedById = AdminId;
            c.Resolution = "Отзыв удалён администратором";
        }

        _notifications.Add(review.ClientId, NotificationType.ContentRemoved,
            $"Ваш отзыв удалён администратором: {reason}");
        _audit.Add(AdminId, "review.delete", "Review", review.Id, $"Отзыв №{review.Id}", reason);

        _db.Reviews.Remove(review);
        await _db.SaveChangesAsync();

        _logger.LogWarning("Администратор {AdminId} удалил отзыв {ReviewId}", AdminId, id);

        await _realtime.NotificationsChangedAsync(review.ClientId, review.PerformerId);
        await _realtime.AdminChangedAsync();

        return NoContent();
    }

    // Удалить публичный ответ мастера на отзыв
    [HttpDelete("{id:int}/reply")]
    public async Task<ActionResult<ReviewDto>> DeleteReply(int id, [FromBody] AdminRequiredReasonRequest request)
    {
        var review = await _db.Reviews.FindAsync(id);
        if (review == null)
            return NotFound(new { error = "Отзыв не найден" });

        if (review.ReplyText == null)
            return Conflict(new { error = "У отзыва нет ответа мастера" });

        var reason = request.Reason.Trim();
        review.ReplyText = null;
        review.RepliedAt = null;

        _notifications.Add(review.PerformerId, NotificationType.ContentRemoved,
            $"Ваш ответ на отзыв удалён администратором: {reason}");
        _audit.Add(AdminId, "review.delete_reply", "Review", review.Id, $"Отзыв №{review.Id}", reason);
        await _db.SaveChangesAsync();

        await _realtime.NotificationsChangedAsync(review.PerformerId);
        await _realtime.AdminChangedAsync();

        var dto = await _db.Reviews.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(ReviewProjection.ToDto)
            .FirstAsync();

        return Ok(dto);
    }

    private async Task<ActionResult<ReviewDto>> SetHidden(int id, bool hidden)
    {
        var review = await _db.Reviews.FindAsync(id);
        if (review == null)
            return NotFound(new { error = "Отзыв не найден" });

        review.IsHidden = hidden;
        _audit.Add(int.Parse(User.FindFirst("sub")!.Value), hidden ? "review.hide" : "review.show",
            "Review", review.Id, $"Отзыв №{review.Id}");
        await _db.SaveChangesAsync();

        _logger.LogWarning("Администратор {AdminId} {Action} отзыв {ReviewId}",
            User.FindFirst("sub")?.Value,
            hidden ? "скрыл" : "вернул",
            review.Id);

        var dto = await _db.Reviews
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(ReviewProjection.ToDto)
            .FirstAsync();

        return Ok(dto);
    }
}