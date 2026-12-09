using FixHub.Api.Models;

namespace FixHub.Api.Common;

// Аккаунт, который пользователь удалил сам, обезличивается: имя, почта и документы стираются.
// Вернуть такого человека администратор уже не может, поэтому его нужно отличать от «мягко» удалённого админом
public static class DeletedAccounts
{
    public const string EmailDomain = "@deleted.invalid";
    public const string SelfDeleteReason = "Пользователь удалил аккаунт сам";

    public static string EmailFor(int userId) => $"deleted-{userId}{EmailDomain}";

    public static bool IsAnonymized(User user) =>
        user.Email.EndsWith(EmailDomain, StringComparison.OrdinalIgnoreCase);
}
