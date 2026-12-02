using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace FixHub.Api.Common;

// Строгая проверка адреса при регистрации: только латиница, цифры и обычные знаки.
// Атрибут [EmailAddress] пропускает кириллицу и любые символы, поэтому для новых аккаунтов его мало.
// Что ящик настоящий, доказывает только письмо со ссылкой (EmailConfirmationService).
public static class EmailRules
{
    public const string Message = "Укажите настоящий адрес почты латиницей, например name@mail.com";

    // имя ящика: части из букв и цифр через одиночные . _ % + -, без точки в начале, в конце и подряд
    // домен: метки из букв, цифр и дефиса (дефис не с краю), в конце зона из 2-24 букв
    // \z вместо $: иначе пропускается перевод строки в конце
    private static readonly Regex Pattern = new(
        @"^[a-zA-Z0-9]+([._%+\-][a-zA-Z0-9]+)*@([a-zA-Z0-9]([a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,24}\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsValid(string? email)
    {
        if (string.IsNullOrEmpty(email) || email.Length > 254)
            return false;

        // юникодные «двойники» латинских букв и кириллицу отсекаем сразу
        foreach (var c in email)
            if (c > 127) return false;

        var at = email.IndexOf('@');
        if (at < 1 || at > 64)
            return false;

        return Pattern.IsMatch(email);
    }
}

public class StrictEmailAttribute : ValidationAttribute
{
    public StrictEmailAttribute() : base(EmailRules.Message)
    {
    }

    // пустое значение отдаём атрибуту [Required]
    public override bool IsValid(object? value) => value is not string s || s.Length == 0 || EmailRules.IsValid(s.Trim());
}
