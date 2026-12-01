using System.Text.RegularExpressions;

namespace FixHub.Api.Services;

// Разбор поискового запроса: «починить трубы» находит услуги сантехников, даже если этих слов нет в названии.
// Слова приводятся к основе и дополняются словами той же темы. Новые темы и слова добавляются в Topics.
public class SearchQuery
{
    // Triggers: с чего начинается слово клиента. Terms: что тогда искать в услугах
    private sealed record Topic(string[] Triggers, string[] Terms);

    private static readonly Topic[] Topics =
    {
        // сантехника
        new(new[] { "труб", "сантех", "смесител", "кран", "унитаз", "раковин", "засор", "протек", "протеч", "теч", "канализац", "водопровод", "ванн" },
            new[] { "сантех", "труб", "смесител", "кран", "унитаз", "раковин", "засор", "канализац", "водопровод" }),
        // бытовая техника
        new(new[] { "стиральн", "стиралк", "холодильн", "посудомо", "духовк", "плита", "плиту", "плиты", "телевизор", "микроволнов", "техник" },
            new[] { "техник", "стиральн", "холодильн", "посудомо", "духов", "телевизор", "микроволнов" }),
        // уборка
        new(new[] { "уборк", "убрат", "убер", "прибрат", "клининг", "помыт", "помой", "мыть", "мытье", "пыль", "грязн", "химчистк", "почист" },
            new[] { "уборк", "клининг", "мыть", "химчистк", "чистк" }),
        // занятия
        new(new[] { "репетитор", "математик", "физик", "англий", "урок", "занят", "учить", "обучен", "экзамен", "подготовк" },
            new[] { "репетитор", "урок", "заняти", "обучен" }),
        // фото
        new(new[] { "фото", "сфотограф", "съемк", "снимк" },
            new[] { "фото", "съемк" }),
        // компьютеры
        new(new[] { "компьютер", "ноутбук", "windows", "виндовс", "вирус", "антивирус", "программ" },
            new[] { "компьютер", "ноутбук", "антивирус" }),
        // электрика
        new(new[] { "розетк", "проводк", "электри", "люстр", "выключател", "светильник" },
            new[] { "электри", "розетк", "проводк", "люстр", "выключател", "светильник" }),
    };

    // Слова о действии: если в запросе есть тема («починить трубы»), они не учитываются
    private static readonly string[] Actions =
        { "почин", "чинить", "ремонт", "отремонт", "сломал", "поломк", "замен", "поменя", "установ", "постав", "сделат" };

    private static readonly HashSet<string> StopWords = new()
    {
        "мне", "нам", "нужно", "нужен", "нужна", "нужны", "надо", "хочу", "в", "во", "на", "и", "для", "с", "со", "по",
        "у", "от", "из", "или", "мой", "моя", "мое", "мою", "мои", "кто", "где", "как", "не", "найти", "ищу",
        "мастер", "мастера", "услуга", "услуги", "услугу", "помощь", "помочь", "пожалуйста"
    };

    private static readonly string[] Endings =
    {
        "ами", "ями", "ого", "его", "ому", "ему", "ыми", "ими",
        "ах", "ях", "ов", "ев", "ей", "ой", "ый", "ий", "ая", "яя", "ое", "ее", "ые", "ие", "ую", "юю", "ом", "ем", "ам", "ям", "ть",
        "а", "я", "ы", "и", "у", "ю", "е", "о", "ь"
    };

    // Регулярные выражения PostgreSQL. null: в запросе не осталось значимых слов
    // Direct: слова самого клиента, Expanded: они же плюс слова тех же тем
    public string? Direct { get; private init; }
    public string? Expanded { get; private init; }

    public static SearchQuery Parse(string text)
    {
        var words = Regex.Split(text.ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{Nd}\-]+")
            .Select(w => w.Trim('-'))
            .Where(w => w.Length > 1 && !StopWords.Contains(w))
            .Distinct()
            .ToList();

        var withTopic = words.Where(w => FindTopic(w) != null).ToList();

        // тема есть: слова о действии и всё остальное не расширяют поиск
        if (withTopic.Count > 0)
            words = words.Where(w => !IsAction(w)).ToList();

        var direct = words.Select(Stem).ToList();
        var expanded = new List<string>();

        if (withTopic.Count > 0)
        {
            expanded.AddRange(withTopic.Select(Stem));
            expanded.AddRange(withTopic.SelectMany(w => FindTopic(w)!.Terms));
        }
        else
        {
            expanded.AddRange(direct);
            if (words.Any(IsAction))
                expanded.AddRange(new[] { "ремонт", "почин" });
        }

        return new SearchQuery { Direct = Pattern(direct), Expanded = Pattern(expanded) };
    }

    private static Topic? FindTopic(string word) =>
        Topics.FirstOrDefault(t => t.Triggers.Any(word.StartsWith));

    private static bool IsAction(string word) => Actions.Any(word.StartsWith);

    // грубое отсечение окончания: «трубы» -> «труб», «математике» -> «математик»
    private static string Stem(string word)
    {
        if (word.Length < 4 || !word.All(c => c is >= 'а' and <= 'я'))
            return word;

        var ending = Endings.FirstOrDefault(e => word.EndsWith(e) && word.Length - e.Length >= 3);
        return ending == null ? word : word[..^ending.Length];
    }

    // \m в PostgreSQL означает начало слова. Буква «е» совпадает и с «ё»
    private static string? Pattern(IEnumerable<string> stems)
    {
        var parts = stems.Distinct().Select(s => Regex.Escape(s).Replace("е", "[её]")).ToList();
        return parts.Count == 0 ? null : @"\m(" + string.Join("|", parts) + ")";
    }
}
