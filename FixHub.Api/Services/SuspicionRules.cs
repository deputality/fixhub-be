namespace FixHub.Api.Services;

// Пороги «подозрительного» аккаунта. Одни и те же значения используются и в фильтре, и в подписях
public static class SuspicionRules
{
    public const int ComplaintsLimit = 3;
    public const int SameIpLimit = 5;

    public static List<string> Reasons(bool emailLooksFake, int complaints, int sameIp)
    {
        var reasons = new List<string>();
        if (emailLooksFake) reasons.Add("Бессмысленный адрес почты");
        if (sameIp >= SameIpLimit) reasons.Add($"С одного IP зарегистрировано аккаунтов: {sameIp}");
        if (complaints >= ComplaintsLimit) reasons.Add($"Жалоб: {complaints}");
        return reasons;
    }
}
