namespace FixHub.Api.Services;

// Ограничения для мастера, которого администратор ещё не проверил.
// Единственное место с цифрами: контроллеры и фронтенд берут лимиты отсюда.
public record PerformerLimits(int MaxServices, int MaxPortfolioItems, int MaxOffersPerDay)
{
    public static readonly PerformerLimits Unverified = new(MaxServices: 3, MaxPortfolioItems: 5, MaxOffersPerDay: 3);
    public static readonly PerformerLimits Verified = new(MaxServices: int.MaxValue, MaxPortfolioItems: 30, MaxOffersPerDay: int.MaxValue);

    public static PerformerLimits For(bool isVerified) => isVerified ? Verified : Unverified;

    public static string OffersMessage(int max) =>
        $"Непроверенный мастер может отправить не больше {max} предложений в сутки. Пройдите проверку, чтобы снять ограничение";

    public static string ServicesMessage(int max) =>
        $"Непроверенный мастер может опубликовать не больше {max} услуг. Пройдите проверку, чтобы добавить больше";

    public static string PortfolioMessage(int max) =>
        $"Непроверенный мастер может добавить не больше {max} работ в портфолио. Пройдите проверку, чтобы добавить больше";
}
