using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

// Удаление одного сообщения из чата (чаты целиком: AdminChatsController)
[ApiController]
[Route("api/admin/messages")]
[Authorize(Roles = "Admin")]
public class AdminMessagesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    private readonly IRealtimeNotifier _realtime;
    private readonly ILogger<AdminMessagesController> _logger;

    public AdminMessagesController(AppDbContext db, IAuditService audit, IRealtimeNotifier realtime,
        ILogger<AdminMessagesController> logger)
    {
        _db = db;
        _audit = audit;
        _realtime = realtime;
        _logger = logger;
    }

    private int AdminId => int.Parse(User.FindFirst("sub")!.Value);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromBody] AdminRequiredReasonRequest request)
    {
        var message = await _db.OrderMessages
            .Include(m => m.Order)
            .FirstOrDefaultAsync(m => m.Id == id);
        if (message == null)
            return NotFound(new { error = "Сообщение не найдено" });

        _audit.Add(AdminId, "message.delete", "Message", message.Id, $"Сообщение №{message.Id} (заказ №{message.OrderId})",
            request.Reason.Trim());
        _db.OrderMessages.Remove(message);
        await _db.SaveChangesAsync();

        _logger.LogWarning("Администратор {AdminId} удалил сообщение {MessageId}", AdminId, id);

        await _realtime.NotificationsChangedAsync(message.Order.ClientId, message.Order.PerformerId);
        await _realtime.AdminChangedAsync();

        return NoContent();
    }
}
