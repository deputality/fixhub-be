namespace FixHub.Api.Models;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = null!;
    public string PasswordHash { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Phone { get; set; }
    public string? Bio { get; set; }

    // Профессиональные данные исполнителя (для клиентов и администратора не заполняются)
    public string? Specialization { get; set; }
    public int? ExperienceYears { get; set; }
    public string? City { get; set; }
    public string? ServiceArea { get; set; }

    // Точка на карте, от которой мастер выезжает (округляется до ~1 км, точный адрес не хранится)
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? AvatarUrl { get; set; }

    // Отметка «Проверенный мастер»: ставится после проверки документов
    public bool IsVerified { get; set; }
    public UserRole Role { get; set; }
    public bool IsBlocked { get; set; }

    // Почта подтверждена переходом по ссылке из письма (или входом через Google).
    // Пока не подтверждена, человек может смотреть каталог, но не делает заказы и не публикует услуги
    public bool EmailConfirmed { get; set; }


    // «Мягкое» удаление администратором: строка остаётся, вход закрыт (IsBlocked = true),
    // а BlockedBeforeDelete помнит, был ли человек заблокирован до удаления, чтобы вернуть всё как было
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeleteReason { get; set; }
    public bool BlockedBeforeDelete { get; set; }


    // Откуда зарегистрировался: нужно, чтобы замечать десятки аккаунтов с одного адреса
    public string? RegistrationIp { get; set; }

    // Адрес почты похож на случайный набор символов (считается при регистрации)
    public bool EmailLooksFake { get; set; }

    // Администратор отклонил проверку (причина ушла мастеру уведомлением). Новая загрузка документа сбрасывает отметку
    public DateTime? VerificationRejectedAt { get; set; }

    // Когда мастеру напомнили загрузить документы (одно напоминание)
    public DateTime? DocsReminderSentAt { get; set; }

    // В базе лежит только хэш токена из письма; SentAt нужен для срока жизни ссылки и паузы между письмами
    public string? EmailConfirmationTokenHash { get; set; }
    public DateTime? EmailConfirmationSentAt { get; set; }

    // Версия сессий: попадает в токен. Увеличиваем (смена или сброс пароля), и все выданные раньше токены перестают работать
    public int TokenVersion { get; set; }

    // Присылать ли уведомления о заказах на почту
    public bool EmailNotifications { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}