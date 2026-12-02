using FixHub.Api.Common;
using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

// Портфолио мастера: работы «до/после». Фото загружаются через POST /api/performer/uploads,
// сюда приходят только их адреса. Публичный список лежит в PerformersController.
[ApiController]
[Route("api/performer/portfolio")]
[Authorize(Roles = "Performer")]
public class PortfolioController : ControllerBase
{
    private const int MaxExtraPhotos = 10;
    private const string UploadsPrefix = "/uploads/";

    private readonly AppDbContext _db;

    public PortfolioController(AppDbContext db)
    {
        _db = db;
    }

    private int CurrentUserId => int.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<ActionResult<List<PortfolioItemDto>>> GetMine()
    {
        var userId = CurrentUserId;

        var items = await _db.PortfolioItems
            .AsNoTracking()
            .Include(p => p.Photos)
            .Where(p => p.PerformerId == userId)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .ToListAsync();

        return Ok(items.Select(ToDto).ToList());
    }

    [HttpPost]
    [RequireConfirmedEmail]
    [RequirePerformerStage]
    public async Task<ActionResult<PortfolioItemDto>> Create(PortfolioItemRequest request)
    {
        var userId = CurrentUserId;

        var error = Validate(request);
        if (error != null)
            return BadRequest(new { error });

        var isVerified = await _db.Users.Where(u => u.Id == userId).Select(u => u.IsVerified).FirstAsync();
        var limits = PerformerLimits.For(isVerified);

        if (await _db.PortfolioItems.CountAsync(p => p.PerformerId == userId) >= limits.MaxPortfolioItems)
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = isVerified
                    ? $"В портфолио не больше {limits.MaxPortfolioItems} работ"
                    : PerformerLimits.PortfolioMessage(limits.MaxPortfolioItems)
            });

        var item = new PortfolioItem
        {
            PerformerId = userId,
            Title = request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            BeforeUrl = string.IsNullOrWhiteSpace(request.BeforeUrl) ? null : request.BeforeUrl.Trim(),
            AfterUrl = request.AfterUrl.Trim(),
            Photos = BuildPhotos(request)
        };

        _db.PortfolioItems.Add(item);
        await _db.SaveChangesAsync();

        return Ok(ToDto(item));
    }

    [HttpPut("{id:int}")]
    [RequirePerformerStage]
    public async Task<ActionResult<PortfolioItemDto>> Update(int id, PortfolioItemRequest request)
    {
        var error = Validate(request);
        if (error != null)
            return BadRequest(new { error });

        var userId = CurrentUserId;
        var item = await _db.PortfolioItems
            .Include(p => p.Photos)
            .FirstOrDefaultAsync(p => p.Id == id && p.PerformerId == userId);

        if (item == null)
            return NotFound(new { error = "Работа не найдена" });

        item.Title = request.Title.Trim();
        item.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        item.BeforeUrl = string.IsNullOrWhiteSpace(request.BeforeUrl) ? null : request.BeforeUrl.Trim();
        item.AfterUrl = request.AfterUrl.Trim();

        // список доп. фото заменяется целиком
        _db.PortfolioPhotos.RemoveRange(item.Photos);
        item.Photos = BuildPhotos(request);

        await _db.SaveChangesAsync();
        return Ok(ToDto(item));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = CurrentUserId;
        var item = await _db.PortfolioItems.FirstOrDefaultAsync(p => p.Id == id && p.PerformerId == userId);

        if (item == null)
            return NotFound(new { error = "Работа не найдена" });

        _db.PortfolioItems.Remove(item);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // Принимаем только адреса наших загрузок, чужие ссылки на картинки в портфолио не нужны
    private static string? Validate(PortfolioItemRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return "Укажите название работы";

        if (!IsUploadUrl(request.AfterUrl))
            return "Загрузите фото результата";

        if (!string.IsNullOrWhiteSpace(request.BeforeUrl) && !IsUploadUrl(request.BeforeUrl))
            return "Некорректное фото «до»";

        var extra = request.PhotoUrls ?? new List<string>();
        if (extra.Count > MaxExtraPhotos)
            return $"Дополнительных фото не больше {MaxExtraPhotos}";

        if (extra.Any(u => !IsUploadUrl(u)))
            return "Некорректное дополнительное фото";

        return null;
    }

    private static List<PortfolioPhoto> BuildPhotos(PortfolioItemRequest request) =>
        (request.PhotoUrls ?? new List<string>())
            .Select(u => u.Trim())
            .Distinct()
            .Select((u, i) => new PortfolioPhoto { Url = u, SortOrder = i })
            .ToList();

    private static bool IsUploadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.Trim().StartsWith(UploadsPrefix, StringComparison.Ordinal)
        && !url.Contains("..")
        && !url.Contains('\\');

    public static PortfolioItemDto ToDto(PortfolioItem p) => new()
    {
        Id = p.Id,
        Title = p.Title,
        Description = p.Description,
        BeforeUrl = p.BeforeUrl,
        AfterUrl = p.AfterUrl,
        PhotoUrls = p.Photos.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => x.Url).ToList(),
        CreatedAt = p.CreatedAt
    };
}
