using System.Text.RegularExpressions;

namespace FixHub.Api.Services;

public static class SuspiciousEmail
{
    // «asdfgh@», «qqqqq1@», «x12345678@»: повторы, почти одни цифры или длинный набор без гласных.
    // Метка только подсказывает администратору, куда смотреть, и ничего не блокирует сама.
    public static bool LooksFake(string email)
    {
        var name = Regex.Replace(email.Split('@')[0].ToLowerInvariant(), "[^a-zа-я0-9]", "");
        if (name.Length < 5) return false;

        if (Regex.IsMatch(name, @"(.)\1{3,}")) return true;

        var digits = name.Count(char.IsDigit);
        if ((double)digits / name.Length >= 0.7) return true;

        var letters = Regex.Replace(name, @"\d", "");
        return letters.Length >= 6 && !Regex.IsMatch(letters, "[aeiouyауоыиэяюёе]");
    }
}
