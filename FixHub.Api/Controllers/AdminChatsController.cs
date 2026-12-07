using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

// Модерация чатов: список переписок (по одной на заказ), просмотр переписки и удаление чата целиком
[ApiController]
[Route("api/admin/chats")]
[Authorize(Roles = "Admin")]
public class AdminChatsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    private readonly IRealtimeNotifier _realtime;
    private readonly ILogger<AdminChatsController> _logger;

    public AdminChatsController(AppDbContext db, IAuditService audit, IRealtimeNotifier realtime,
        ILogger<AdminChatsController> logger)
    {
        _db = db;
        _audit = audit;
        _realtime = realtime;
        _logger = logger;
    }

    private int AdminId => int.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminChatDto>>> Search([FromQuery] AdminChatQuery query)
    {
        var messages = _db.OrderMessages.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var pattern = $"%{term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            var byNumber = int.TryParse(term.TrimStart('#', '№'), out var orderId) ? orderId : (int?)null;

            messages = messages.Where(m =>
                m.OrderId == byNumber ||
                EF.Functions.ILike(m.Order.Client.FullName, pattern) ||
                EF.Functions.ILike(m.Order.Performer.FullName, pattern) ||
                EF.Functions.ILike(m.Text, pattern));
        }

        var grouped = messages
            .GroupBy(m => m.OrderId)
            .Select(g => new
            {
                OrderId = g.Key,
                Count = g.Count(),
                LastId = g.Max(m => m.Id),
                LastAt = g.Max(m => m.CreatedAt)
            });

        var total = await grouped.CountAsync();

        var page = await grouped
            .OrderByDescending(g => g.LastAt).ThenByDescending(g => g.OrderId)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        var orderIds = page.Select(g => g.OrderId).ToList();
        var lastIds = page.Select(g => g.LastId).ToList();

        var orders = await _db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.ClientId, ClientName = o.Client.FullName, o.PerformerId, PerformerName = o.Performer.FullName })
            .ToDictionaryAsync(o => o.Id);

        var lastTexts = await _db.OrderMessages.AsNoTracking()
            .Where(m => lastIds.Contains(m.Id))
            .Select(m => new { m.Id, m.Text })
            .ToDictionaryAsync(m => m.Id, m => m.Text);

        var items = page.Select(g =>
        {
            var o = orders[g.OrderId];
            return new AdminChatDto
            {
                OrderId = g.OrderId,
                ClientId = o.ClientId,
                ClientName = o.ClientName,
                PerformerId = o.PerformerId,
                PerformerName = o.PerformerName,
                MessagesCount = g.Count,
                LastMessageText = lastTexts.GetValueOrDefault(g.LastId, ""),
                LastMessageAt = g.LastAt
            };
        }).ToList();

        return Ok(new PagedResult<AdminChatDto>
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)query.PageSize)
        });
    }

    // Вся переписка по заказу. Прочитанность не трогаем: админ читает «молча»
    [HttpGet("{orderId:int}")]
    public async Task<ActionResult<AdminChatDetailDto>> Get(int orderId)
    {
        var order = await _db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new AdminChatDetailDto
            {
                OrderId = o.Id,
                ClientId = o.ClientId,
                ClientName = o.Client.FullName,
                PerformerId = o.PerformerId,
                PerformerName = o.Performer.FullName
            })
            .FirstOrDefaultAsync();
        if (order == null)
            return NotFound(new { error = "Заказ не найден" });

        order.Messages = await _db.OrderMessages.AsNoTracking()
            .Where(m => m.OrderId == orderId)
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new AdminMessageDto
            {
                Id = m.Id,
                OrderId = m.OrderId,
                SenderId = m.SenderId,
                SenderName = m.Sender.FullName,
                SenderRole = m.Sender.Role.ToString(),
                Text = m.Text,
                CreatedAt = m.CreatedAt
            })
            .ToListAsync();

        return Ok(order);
    }

    // Удалить всю переписку по заказу
    [HttpDelete("{orderId:int}")]
    public async Task<IActionResult> Delete(int orderId, [FromBody] AdminRequiredReasonRequest request)
    {
        var order = await _db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.ClientId, o.PerformerId })
            .FirstOrDefaultAsync();
        if (order == null)
            return NotFound(new { error = "Заказ не найден" });

        var messages = await _db.OrderMessages.Where(m => m.OrderId == orderId).ToListAsync();
        if (messages.Count == 0)
            return NotFound(new { error = "В чате нет сообщений" });

        _audit.Add(AdminId, "chat.delete", "Chat", orderId, $"Чат по заказу №{orderId}",
            $"Удалено сообщений: {messages.Count}. {request.Reason.Trim()}");
        _db.OrderMessages.RemoveRange(messages);
        await _db.SaveChangesAsync();

        _logger.LogWarning("Администратор {AdminId} удалил чат по заказу {OrderId} ({Count} сообщений)",
            AdminId, orderId, messages.Count);

        await _realtime.NotificationsChangedAsync(order.ClientId, order.PerformerId);
        await _realtime.AdminChangedAsync();

        return NoContent();
    }
}
