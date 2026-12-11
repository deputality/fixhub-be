using System.Linq.Expressions;
using System.Text.RegularExpressions;
using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using FixHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Controllers;

[ApiController]
[Route("api/catalog")]
public class CatalogController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PerformerAccessService _access;

    public CatalogController(AppDbContext db, PerformerAccessService access)
    {
        _db = db;
        _access = access;
    }

    private Expression<Func<Service, ServiceDto>> ToDto => ServiceProjection.ToDto(_db);

    // В каталог попадают только услуги, доступные клиенту (общее правило в ServiceProjection.IsVisible)
    private IQueryable<Service> Visible() =>
        _db.Services
            .AsNoTracking()
            .Where(_access.VisibleServices);

    [HttpGet]
    public async Task<ActionResult<PagedResult<ServiceDto>>> Search([FromQuery] CatalogQuery query)
    {
        if (query.MinPrice != null && query.MaxPrice != null && query.MinPrice > query.MaxPrice)
            return BadRequest(new { error = "Минимальная цена не может быть больше максимальной" });

        if ((query.Lat == null) != (query.Lng == null))
            return BadRequest(new { error = "Укажите и широту, и долготу" });

        var hasPoint = query.Lat != null && query.Lng != null;
        if (!hasPoint && (query.RadiusKm != null || query.Sort == CatalogSort.Distance))
            return BadRequest(new { error = "Для поиска по расстоянию нужна точка на карте (lat и lng)" });

        var q = Visible();

        if (!string.IsNullOrWhiteSpace(query.Location))
        {
            var place = $"%{EscapeLike(query.Location.Trim())}%";
            q = q.Where(s => EF.Functions.ILike(s.Performer.City!, place)
                          || EF.Functions.ILike(s.Performer.ServiceArea!, place));
        }

        // выражение расстояния нужно и для радиуса, и для сортировки
        var distance = hasPoint ? GeoMath.DistanceFrom(query.Lat!.Value, query.Lng!.Value) : null;

        // мастера без точки на карте под радиус не попадают (расстояние у них NULL)
        if (hasPoint && query.RadiusKm != null)
            q = q.Where(GeoMath.Within(query.Lat!.Value, query.Lng!.Value, query.RadiusKm.Value));

        // фраза целиком в названии, а также слова запроса и слова той же темы
        string? phrase = null;
        SearchQuery? words = null;

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var like = phrase = $"%{EscapeLike(query.Search.Trim())}%";
            words = SearchQuery.Parse(query.Search);

            if (words.Direct == null || words.Expanded == null)
            {
                q = q.Where(s => EF.Functions.ILike(s.Title, like));
            }
            else
            {
                var direct = words.Direct;
                var expanded = words.Expanded;

                q = q.Where(s => EF.Functions.ILike(s.Title, like)
                    || Regex.IsMatch(s.Title, expanded, RegexOptions.IgnoreCase)
                    || Regex.IsMatch(s.Description, direct, RegexOptions.IgnoreCase)
                    || Regex.IsMatch(s.Category.Name, expanded, RegexOptions.IgnoreCase)
                    || (s.Category.Parent != null && Regex.IsMatch(s.Category.Parent.Name, expanded, RegexOptions.IgnoreCase))
                    || (s.Performer.Specialization != null
                        && Regex.IsMatch(s.Performer.Specialization, expanded, RegexOptions.IgnoreCase)));
            }
        }

        if (query.CategoryId != null)
        {
            var categoryId = query.CategoryId.Value;
            // выбранная категория и её прямые подкатегории
            q = q.Where(s => s.CategoryId == categoryId || s.Category.ParentId == categoryId);
        }

        if (query.PerformerId != null)
            q = q.Where(s => s.PerformerId == query.PerformerId);

        if (query.MinPrice != null)
            q = q.Where(s => s.Price >= query.MinPrice);

        if (query.MaxPrice != null)
            q = q.Where(s => s.Price <= query.MaxPrice);

        // услуги без отзывов (рейтинг null) под фильтр не попадают
        if (query.MinRating != null)
        {
            var minRating = query.MinRating.Value;
            q = q.Where(s => _db.Reviews
                .Where(r => r.ServiceId == s.Id && !r.IsHidden)
                .Average(r => (decimal?)r.Rating) >= minRating);
        }

        var totalCount = await q.CountAsync();

        // Id в конце нужен, чтобы порядок на страницах не «прыгал» при равных значениях
        var ordered = query.Sort switch
        {
            CatalogSort.PriceAsc => q.OrderBy(s => s.Price).ThenBy(s => s.Id),
            CatalogSort.PriceDesc => q.OrderByDescending(s => s.Price).ThenBy(s => s.Id),
            CatalogSort.TitleAsc => q.OrderBy(s => s.Title).ThenBy(s => s.Id),
            // в PostgreSQL null при сортировке по убыванию идёт первым,
            // поэтому услуги без отзывов отправляем в конец отдельным признаком
            CatalogSort.RatingDesc => q
                .OrderByDescending(s => _db.Reviews.Any(r => r.ServiceId == s.Id && !r.IsHidden))
                .ThenByDescending(s => _db.Reviews
                    .Where(r => r.ServiceId == s.Id && !r.IsHidden)
                    .Average(r => (decimal?)r.Rating))
                .ThenByDescending(s => _db.Reviews.Count(r => r.ServiceId == s.Id && !r.IsHidden))
                .ThenBy(s => s.Id),
            // NULL в PostgreSQL при сортировке по возрастанию идёт в конце,
            // то есть мастера без точки на карте оказываются последними
            CatalogSort.Distance => q.OrderBy(distance!).ThenBy(s => s.Id),
            CatalogSort.Relevance when phrase != null => ByRelevance(q, phrase, words!),
            _ => q.OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id)
        };

        var items = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(ToDto)
            .ToListAsync();

        items.ForEach(RoundRatings);

        if (hasPoint)
            items.ForEach(s => s.DistanceKm = DistanceTo(s, query.Lat!.Value, query.Lng!.Value));

        return Ok(new PagedResult<ServiceDto>
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)query.PageSize)
        });
    }

    // Сначала совпадения в названии, затем в категории; при равенстве выше рейтинг
    private IOrderedQueryable<Service> ByRelevance(IQueryable<Service> q, string phrase, SearchQuery words)
    {
        var ordered = q.OrderByDescending(s => EF.Functions.ILike(s.Title, phrase));

        if (words.Direct != null && words.Expanded != null)
        {
            var direct = words.Direct;
            var expanded = words.Expanded;

            ordered = ordered
                .ThenByDescending(s => Regex.IsMatch(s.Title, direct, RegexOptions.IgnoreCase))
                .ThenByDescending(s => Regex.IsMatch(s.Category.Name, expanded, RegexOptions.IgnoreCase))
                .ThenByDescending(s => Regex.IsMatch(s.Title, expanded, RegexOptions.IgnoreCase));
        }

        return ordered
            .ThenByDescending(s => _db.Reviews
                .Where(r => r.ServiceId == s.Id && !r.IsHidden)
                .Average(r => (decimal?)r.Rating) ?? 0)
            .ThenBy(s => s.Id);
    }

    // Города мастеров, чьи услуги сейчас есть в каталоге: для подсказок в поиске
    [HttpGet("locations")]
    public async Task<ActionResult<List<string>>> GetLocations()
    {
        var cities = await Visible()
            .Where(s => s.Performer.City != null && s.Performer.City != "")
            .Select(s => s.Performer.City!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync();

        return Ok(cities);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ServiceDto>> GetById(int id)
    {
        var service = await Visible()
            .Where(s => s.Id == id)
            .Select(ToDto)
            .FirstOrDefaultAsync();

        if (service == null)
            return NotFound(new { error = "Услуга не найдена" });

        RoundRatings(service);
        return Ok(service);
    }

    // Нескрытые отзывы об услуге, новые первыми
    [HttpGet("{id:int}/reviews")]
    public async Task<ActionResult<PagedResult<ReviewDto>>> GetReviews(int id, [FromQuery] ReviewQuery query)
    {
        // как и карточка услуги: скрытая услуга «не существует»
        if (!await Visible().AnyAsync(s => s.Id == id))
            return NotFound(new { error = "Услуга не найдена" });

        var q = _db.Reviews
            .AsNoTracking()
            .Where(r => r.ServiceId == id && !r.IsHidden);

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

    private static double? DistanceTo(ServiceDto s, double lat, double lng) =>
        s.PerformerLatitude == null || s.PerformerLongitude == null
            ? null
            : Math.Round(GeoMath.DistanceKm(lat, lng, s.PerformerLatitude.Value, s.PerformerLongitude.Value), 1);

    private static void RoundRatings(ServiceDto s) => ServiceProjection.RoundRatings(s);

    // Спецсимволы LIKE (% и _) в поиске должны считаться обычными буквами
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}