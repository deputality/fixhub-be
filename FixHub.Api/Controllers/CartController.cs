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
[Route("api/cart")]
[Authorize(Roles = "Client")]
public class CartController : ControllerBase
{
    private const int MaxQuantity = 100;

    private readonly AppDbContext _db;
    private readonly PerformerAccessService _access;

    public CartController(AppDbContext db, PerformerAccessService access)
    {
        _db = db;
        _access = access;
    }

    private int CurrentUserId => int.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<ActionResult<CartDto>> Get()
    {
        return Ok(await BuildCart(CurrentUserId));
    }

    [HttpPost("items")]
    public async Task<ActionResult<CartDto>> Add(AddToCartRequest request)
    {
        var userId = CurrentUserId;

        var dateError = ValidateDate(request.DesiredDate);
        if (dateError != null)
            return BadRequest(new { error = dateError });

        var service = await _db.Services
            .FirstOrDefaultAsync(s => s.Id == request.ServiceId);

        if (service == null)
            return NotFound(new { error = "Услуга не найдена" });

        // то же правило доступности, что в каталоге и при оформлении заказа
        if (!(await _access.VisibleServiceIdsAsync(new[] { service.Id })).Contains(service.Id))
            return BadRequest(new { error = "Эта услуга недоступна для заказа" });

        var item = await _db.CartItems
            .FirstOrDefaultAsync(c => c.ClientId == userId && c.ServiceId == service.Id);

        // повторное добавление увеличивает количество, а для почасовой услуги и число занятых часов
        var totalQuantity = (item?.Quantity ?? 0) + request.Quantity;

        var desiredTime = TimeFormat.Parse(request.DesiredTime);
        var slotError = await ScheduleRules.ValidateAsync(
            _db, service.PerformerId, service.Title, request.DesiredDate, desiredTime, required: false,
            ScheduleRules.SlotsFor(service.Unit, totalQuantity));
        if (slotError != null)
            return BadRequest(new { error = slotError });
        if (!await ScheduleRules.HasScheduleAsync(_db, service.PerformerId))
            desiredTime = null;

        if (item == null)
        {
            _db.CartItems.Add(new CartItem
            {
                ClientId = userId,
                ServiceId = service.Id,
                Quantity = request.Quantity,
                DesiredDate = request.DesiredDate,
                DesiredTime = desiredTime,
                Comment = request.Comment?.Trim()
            });
        }
        else
        {
            // повторное добавление той же услуги увеличивает количество
            if (item.Quantity + request.Quantity > MaxQuantity)
                return BadRequest(new { error = $"Количество не может быть больше {MaxQuantity}" });

            item.Quantity += request.Quantity;
            if (request.DesiredDate != null)
            {
                item.DesiredDate = request.DesiredDate;
                item.DesiredTime = desiredTime;
            }
            if (!string.IsNullOrWhiteSpace(request.Comment)) item.Comment = request.Comment.Trim();
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // два одинаковых запроса одновременно упёрлись в уникальный индекс
            return Conflict(new { error = "Корзина изменилась, повторите запрос" });
        }

        return Ok(await BuildCart(userId));
    }

    [HttpPut("items/{id:int}")]
    public async Task<ActionResult<CartDto>> Update(int id, UpdateCartItemRequest request)
    {
        var userId = CurrentUserId;

        var dateError = ValidateDate(request.DesiredDate);
        if (dateError != null)
            return BadRequest(new { error = dateError });

        var item = await _db.CartItems
            .Include(c => c.Service)
            .FirstOrDefaultAsync(c => c.Id == id && c.ClientId == userId);

        if (item == null)
            return NotFound(new { error = "Позиция корзины не найдена" });

        var desiredTime = TimeFormat.Parse(request.DesiredTime);
        var slotError = await ScheduleRules.ValidateAsync(
            _db, item.Service.PerformerId, item.Service.Title, request.DesiredDate, desiredTime, required: false,
            ScheduleRules.SlotsFor(item.Service.Unit, request.Quantity));
        if (slotError != null)
            return BadRequest(new { error = slotError });
        if (!await ScheduleRules.HasScheduleAsync(_db, item.Service.PerformerId))
            desiredTime = null;

        item.Quantity = request.Quantity;
        item.DesiredDate = request.DesiredDate;
        item.DesiredTime = desiredTime;
        item.Comment = request.Comment?.Trim();

        await _db.SaveChangesAsync();
        return Ok(await BuildCart(userId));
    }

    [HttpDelete("items/{id:int}")]
    public async Task<ActionResult<CartDto>> Remove(int id)
    {
        var userId = CurrentUserId;

        var item = await _db.CartItems
            .FirstOrDefaultAsync(c => c.Id == id && c.ClientId == userId);

        if (item == null)
            return NotFound(new { error = "Позиция корзины не найдена" });

        _db.CartItems.Remove(item);
        await _db.SaveChangesAsync();

        return Ok(await BuildCart(userId));
    }

    [HttpDelete]
    public async Task<IActionResult> Clear()
    {
        var userId = CurrentUserId;
        await _db.CartItems.Where(c => c.ClientId == userId).ExecuteDeleteAsync();
        return NoContent();
    }

    private static string? ValidateDate(DateOnly? date)
    {
        // запас в один день из-за разницы часовых поясов
        var earliest = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        if (date != null && date < earliest)
            return "Желаемая дата не может быть в прошлом";
        return null;
    }

    private async Task<CartDto> BuildCart(int userId)
    {
        var items = await _db.CartItems
            .AsNoTracking()
            .Where(c => c.ClientId == userId)
            .OrderBy(c => c.Id)
            .Select(c => new CartItemDto
            {
                Id = c.Id,
                ServiceId = c.ServiceId,
                ServiceTitle = c.Service.Title,
                PhotoUrl = c.Service.PhotoUrl,
                PerformerId = c.Service.PerformerId,
                PerformerName = c.Service.Performer.FullName,
                UnitPrice = c.Service.Price,
                Unit = c.Service.Unit.ToString(),
                Quantity = c.Quantity,
                LineTotal = c.Service.Price * c.Quantity,
                DesiredDate = c.DesiredDate,
                DesiredTimeValue = c.DesiredTime,
                Comment = c.Comment,
                CategoryId = c.Service.CategoryId,
                Rating = _db.Reviews
                    .Where(r => r.ServiceId == c.ServiceId && !r.IsHidden)
                    .Average(r => (decimal?)r.Rating),
                ReviewCount = _db.Reviews.Count(r => r.ServiceId == c.ServiceId && !r.IsHidden)
            })
            .ToListAsync();

        // доступность считается тем же правилом, что в каталоге
        var visible = await _access.VisibleServiceIdsAsync(items.Select(i => i.ServiceId));
        foreach (var item in items)
        {
            item.IsAvailable = visible.Contains(item.ServiceId);
            item.Rating = ReviewProjection.Round(item.Rating);
        }

        return new CartDto
        {
            Items = items,
            // недоступные позиции в сумму не входят: их нельзя оформить
            TotalAmount = items.Where(i => i.IsAvailable).Sum(i => i.LineTotal)
        };
    }
}