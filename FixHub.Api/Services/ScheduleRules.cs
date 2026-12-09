using FixHub.Api.Data;
using FixHub.Api.DTOs;
using FixHub.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Services;

// Расписание мастера и запись на время. Слот всегда длится один час и начинается
// с начала рабочего окна (09:00-18:00 даёт слоты 09:00, 10:00 ... 17:00).
public static class ScheduleRules
{
    public const int SlotMinutes = 60;

    // Часовой пояс, в котором мастера задают расписание (смещение от UTC). Настройка Schedule:UtcOffsetHours, по умолчанию +3.
    // Фиксированное смещение, а не имя пояса: в минимальных Docker-образах базы часовых поясов может не быть
    public static TimeSpan UtcOffset { get; set; } = TimeSpan.FromHours(3);

    public static DateTime LocalNow => DateTime.UtcNow + UtcOffset;

    // Слот уже начался или прошёл
    public static bool IsPast(DateOnly date, TimeOnly time) => date.ToDateTime(time) <= LocalNow;

    // Не даёт двум заказам одновременно занять один слот: проверка «занято» и создание заказа идут в одной транзакции,
    // а чтобы параллельный запрос не проскочил между ними, запросы к одному мастеру выстраиваются в очередь.
    // Блокировка снимается сама при завершении транзакции. Вызывать только внутри транзакции
    public static async Task LockPerformersAsync(AppDbContext db, IEnumerable<int> performerIds)
    {
        // всегда в порядке возрастания, чтобы две корзины с одними и теми же мастерами не заблокировали друг друга
        foreach (var id in performerIds.Distinct().OrderBy(x => x))
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(1001, {id})");
    }

    // ISO-день недели: 1 = понедельник ... 7 = воскресенье
    public static int IsoDay(DateOnly date) => date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    public static IEnumerable<TimeOnly> SlotsOf(WorkingHours hours)
    {
        var t = hours.StartTime;
        while (t.AddMinutes(SlotMinutes) <= hours.EndTime && t.AddMinutes(SlotMinutes) > t)
        {
            yield return t;
            t = t.AddMinutes(SlotMinutes);
        }
    }

    public static Task<bool> HasScheduleAsync(AppDbContext db, int performerId) =>
        db.WorkingHours.AsNoTracking().AnyAsync(w => w.PerformerId == performerId);

    // Сколько слотов подряд занимает позиция: услуга с почасовой ценой на N часов занимает N слотов, штучная один
    public static int SlotsFor(PricingUnit unit, int quantity) =>
        unit == PricingUnit.Hour ? Math.Clamp(quantity, 1, 24) : 1;

    // Слоты, которые занимает позиция, начиная с start
    public static IEnumerable<TimeOnly> Occupied(TimeOnly start, int slots)
    {
        var t = start;
        for (var k = 0; k < slots; k++)
        {
            yield return t;
            var next = t.AddMinutes(SlotMinutes);
            if (next <= t) yield break; // перешагнули полночь, дальше слотов нет
            t = next;
        }
    }

    // Занятые слоты мастера в этот день: позиции заказов, которые не отменены.
    // Многочасовая позиция занимает все свои часы, а не только первый
    public static async Task<HashSet<TimeOnly>> BusyAsync(AppDbContext db, int performerId, DateOnly date)
    {
        var items = await db.OrderItems
            .AsNoTracking()
            .Where(i => i.Order.PerformerId == performerId
                && i.DesiredDate == date
                && i.DesiredTime != null
                && i.Order.Status != OrderStatus.Cancelled)
            .Select(i => new { Time = i.DesiredTime!.Value, i.Quantity, i.Service.Unit })
            .ToListAsync();

        var busy = new HashSet<TimeOnly>();
        foreach (var item in items)
            foreach (var slot in Occupied(item.Time, SlotsFor(item.Unit, item.Quantity)))
                busy.Add(slot);

        return busy;
    }

    // slots: сколько часов подряд нужно клиенту; слот свободен, только если свободны и следующие за ним
    public static async Task<SlotsDto> GetSlotsAsync(AppDbContext db, int performerId, DateOnly date, int slots = 1)
    {
        var result = new SlotsDto { Date = date };

        result.HasSchedule = await HasScheduleAsync(db, performerId);
        if (!result.HasSchedule)
            return result;

        var hours = await db.WorkingHours.AsNoTracking()
            .FirstOrDefaultAsync(w => w.PerformerId == performerId && w.DayOfWeek == IsoDay(date));
        if (hours == null)
            return result;

        var busy = await BusyAsync(db, performerId, date);

        var all = SlotsOf(hours).ToList();
        result.Slots = all
            .Select(t => new SlotDto
            {
                Time = t.ToString("HH:mm"),
                IsFree = !IsPast(date, t) && FitsRun(all, busy, t, slots)
            })
            .ToList();

        return result;
    }

    // Все ли нужные слоты подряд есть в рабочем окне и свободны
    private static bool FitsRun(List<TimeOnly> daySlots, HashSet<TimeOnly> busy, TimeOnly start, int slots) =>
        Occupied(start, slots).Count() == slots
        && Occupied(start, slots).All(t => daySlots.Contains(t) && !busy.Contains(t));

    // Проверка выбранного клиентом времени. Возвращает текст ошибки или null, если всё в порядке.
    // required: true при оформлении заказа, false при добавлении в корзину (время можно выбрать позже).
    // Без расписания время не проверяется и не сохраняется (вызывающий сам обнуляет его).
    // slots: сколько часов подряд занимает позиция (см. SlotsFor)
    public static async Task<string?> ValidateAsync(
        AppDbContext db, int performerId, string serviceTitle, DateOnly? date, TimeOnly? time, bool required,
        int slots = 1)
    {
        if (!await HasScheduleAsync(db, performerId))
            return null;

        // в корзине дату и время выбирают по очереди: пока выбрано одно из двух, это черновик, а не ошибка.
        // Полная пара обязательна только при оформлении
        if (date == null || time == null)
            return required ? $"Выберите дату и время для услуги «{serviceTitle}»" : null;

        var hours = await db.WorkingHours.AsNoTracking()
            .FirstOrDefaultAsync(w => w.PerformerId == performerId && w.DayOfWeek == IsoDay(date.Value));

        var daySlots = hours == null ? new List<TimeOnly>() : SlotsOf(hours).ToList();

        if (!daySlots.Contains(time.Value))
            return $"Мастер не работает в выбранное время («{serviceTitle}»)";

        if (IsPast(date.Value, time.Value))
            return $"Выбранное время уже прошло («{serviceTitle}»), выберите другое";

        var needed = Occupied(time.Value, slots).ToList();
        if (needed.Count < slots || needed.Any(t => !daySlots.Contains(t)))
            return $"Мастер не работает так долго после выбранного времени («{serviceTitle}»): нужно {slots} ч подряд";

        var busy = await BusyAsync(db, performerId, date.Value);
        if (needed.Any(busy.Contains))
            return slots > 1
                ? $"Выбранное время занято на часть из {slots} ч («{serviceTitle}»), выберите другое"
                : $"Выбранное время уже занято («{serviceTitle}»), выберите другое";

        return null;
    }

    // Заявка по цене даёт только дату, без времени: проверяем, что мастер в этот день вообще работает.
    // У мастера без расписания проверять нечего
    public static async Task<string?> ValidateDayAsync(AppDbContext db, int performerId, string serviceTitle, DateOnly? date)
    {
        if (date == null || !await HasScheduleAsync(db, performerId))
            return null;

        if (date.Value < DateOnly.FromDateTime(LocalNow))
            return $"Желаемая дата уже прошла («{serviceTitle}»)";

        var works = await db.WorkingHours.AsNoTracking()
            .AnyAsync(w => w.PerformerId == performerId && w.DayOfWeek == IsoDay(date.Value));

        return works ? null : $"Мастер не работает в этот день («{serviceTitle}»)";
    }
}
