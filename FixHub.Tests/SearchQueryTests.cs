using System.Text.RegularExpressions;
using FixHub.Api.Services;
using Xunit;

namespace FixHub.Tests;

public class SearchQueryTests
{
    // \m есть только в PostgreSQL, для проверки в .NET заменяем на \b
    private static bool Matches(string search, string text) =>
        Regex.IsMatch(text, SearchQuery.Parse(search).Expanded!.Replace(@"\m", @"\b"), RegexOptions.IgnoreCase);

    [Theory]
    [InlineData("починить трубы", "Сантехника")]
    [InlineData("течет кран", "Замена смесителя")]
    [InlineData("убрать квартиру", "Клининг")]
    [InlineData("сломалась стиралка", "Ремонт стиральных машин")]
    [InlineData("репетитор по математике", "Репетиторство")]
    [InlineData("сфотографировать семью", "Фотография")]
    public void Finds_services_of_the_same_topic(string search, string text) =>
        Assert.True(Matches(search, text));

    [Theory]
    [InlineData("починить трубы", "Ремонт стиральных машин")]
    [InlineData("убрать квартиру", "Фотография")]
    public void Skips_other_topics(string search, string text) =>
        Assert.False(Matches(search, text));

    [Fact]
    public void Only_stop_words_give_no_pattern() =>
        Assert.Null(SearchQuery.Parse("мне нужен мастер").Expanded);

    // Кавычки и точки с запятой из запроса не должны попадать в шаблон поиска
    [Theory]
    [InlineData("'; DROP TABLE \"Users\"; --")]
    [InlineData("кран' OR '1'='1")]
    public void Sql_characters_are_removed_from_pattern(string search)
    {
        var pattern = SearchQuery.Parse(search).Expanded;

        Assert.NotNull(pattern);
        Assert.DoesNotContain("'", pattern);
        Assert.DoesNotContain(";", pattern);
        Assert.DoesNotContain("\"", pattern);
    }
}
