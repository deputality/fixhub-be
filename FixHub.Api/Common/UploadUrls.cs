namespace FixHub.Api.Common;

// Адреса наших загруженных файлов (/uploads/...). Принимаем только их, а не произвольные ссылки:
// внешняя картинка позволяет следить за посетителями (IP, время просмотра) и подсунуть чужой контент
public static class UploadUrls
{
    public const string Prefix = "/uploads/";

    public static bool IsValid(string? url, int maxLength = 300)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var value = url.Trim();

        return value.Length <= maxLength
            && value.StartsWith(Prefix, StringComparison.Ordinal)
            && value.Length > Prefix.Length
            && !value.Contains("..")
            && !value.Contains('\\')
            && !value.Contains('?')
            && !value.Contains('#')
            && !value.Contains("//")
            && !value.Any(char.IsControl);
    }
}
