using System.ComponentModel.DataAnnotations;
using FixHub.Api.Models;

namespace FixHub.Api.DTOs;

public class ProfileDto
{
    public int Id { get; set; }
    public string Email { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Phone { get; set; }
    public string? Bio { get; set; }
    public string Role { get; set; } = null!;

    public string? Specialization { get; set; }
    public int? ExperienceYears { get; set; }
    public string? City { get; set; }
    public string? ServiceArea { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? AvatarUrl { get; set; }
    public bool IsVerified { get; set; }
    public bool EmailNotifications { get; set; }
}

public class UpdateProfileRequest
{
    [Required, MaxLength(200)]
    public string FullName { get; set; } = null!;

    [MaxLength(30)]
    public string? Phone { get; set; }

    [MaxLength(2000)]
    public string? Bio { get; set; }

    // Поля ниже заполняет только исполнитель; у остальных ролей они игнорируются
    [MaxLength(100)]
    public string? Specialization { get; set; }

    [Range(0, 80)]
    public int? ExperienceYears { get; set; }

    [MaxLength(100)]
    public string? City { get; set; }

    [MaxLength(200)]
    public string? ServiceArea { get; set; }

    // Точка на карте: задаются только вместе, сервер округляет их до ~1 км
    [Range(-90, 90)]
    public double? Latitude { get; set; }

    [Range(-180, 180)]
    public double? Longitude { get; set; }

    // Адрес, который вернула загрузка фото (/api/performer/uploads)
    [MaxLength(300)]
    public string? AvatarUrl { get; set; }
}

public class PerformerStatsDto
{
    public int CompletedOrders { get; set; }
    public decimal CompletedAmount { get; set; }
    public int NewOrders { get; set; }
    public int ActiveOrders { get; set; }      // подтверждены или в работе
    public int CancelledOrders { get; set; }
}

public class AdminUserDto
{
    public int Id { get; set; }
    public string Email { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Phone { get; set; }
    public string Role { get; set; } = null!;
    public bool IsBlocked { get; set; }

    // Отметка «Проверенный мастер»; для клиентов и админа всегда false
    public bool IsVerified { get; set; }

    // Сколько документов для проверки загрузил мастер
    public int DocumentsCount { get; set; }
    public DateTime CreatedAt { get; set; }

    // Почта подтверждена ссылкой из письма
    public bool EmailConfirmed { get; set; }

    // Проверка отклонена администратором и с тех пор не загружались новые документы
    public DateTime? VerificationRejectedAt { get; set; }

    // «Мягко» удалён: вход закрыт, но данные целы и удаление можно отменить
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeleteReason { get; set; }

    // Для меток «подозрительный»
    public int ComplaintsCount { get; set; }
    public int RegistrationsFromSameIp { get; set; }
    public bool EmailLooksFake { get; set; }
    public List<string> SuspicionReasons { get; set; } = new();
}

public class AdminUserQuery
{
    [MaxLength(100)]
    public string? Search { get; set; }

    public UserRole? Role { get; set; }
    public bool? IsBlocked { get; set; }

    // true / false: только проверенные / только непроверенные
    public bool? IsVerified { get; set; }

    // true: только удалённые, по умолчанию удалённые в списке не показываются
    public bool? IsDeleted { get; set; }

    // true / false: только с подтверждённой / только с неподтверждённой почтой
    public bool? EmailConfirmed { get; set; }

    // Зарегистрированные за последние N часов (например, 24)
    [Range(1, 24 * 365)]
    public int? RegisteredWithinHours { get; set; }

    // true: только подозрительные (см. SuspicionRules)
    public bool? Suspicious { get; set; }

    // true: мастера в очереди на проверку (не проверены, не заблокированы, не удалены, проверку не отклоняли)
    public bool? VerificationPending { get; set; }

    // true / false: есть ли у пользователя загруженные документы
    public bool? HasDocuments { get; set; }

    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;

    [Range(1, 50)]
    public int PageSize { get; set; } = 20;
}

// Причина действия: попадает в журнал аудита (поле Details)
public class AdminReasonRequest
{
    [MaxLength(500)]
    public string? Reason { get; set; }
}

public class AdminRejectVerificationRequest
{
    [Required, MinLength(3), MaxLength(500)]
    public string Reason { get; set; } = null!;
}

public class AdminDeleteUserRequest
{
    [Required, MinLength(3), MaxLength(500)]
    public string Reason { get; set; } = null!;
}

// Причина для удаления контента администратором (отзыв, ответ мастера, сообщение, жалоба)
public class AdminRequiredReasonRequest
{
    [Required, MinLength(3), MaxLength(500)]
    public string Reason { get; set; } = null!;
}

// Сообщение чата в админке
public class AdminMessageDto
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int SenderId { get; set; }
    public string SenderName { get; set; } = null!;
    public string SenderRole { get; set; } = null!;
    public string Text { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}

// Строка списка чатов: одна на заказ
public class AdminChatDto
{
    public int OrderId { get; set; }
    public int ClientId { get; set; }
    public string ClientName { get; set; } = null!;
    public int PerformerId { get; set; }
    public string PerformerName { get; set; } = null!;
    public int MessagesCount { get; set; }
    public string LastMessageText { get; set; } = "";
    public DateTime LastMessageAt { get; set; }
}

// Открытый чат: участники и вся переписка по порядку
public class AdminChatDetailDto
{
    public int OrderId { get; set; }
    public int ClientId { get; set; }
    public string ClientName { get; set; } = null!;
    public int PerformerId { get; set; }
    public string PerformerName { get; set; } = null!;
    public List<AdminMessageDto> Messages { get; set; } = new();
}

public class AdminChatQuery
{
    [MaxLength(100)]
    public string? Search { get; set; }

    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;

    [Range(1, 100)]
    public int PageSize { get; set; } = 20;
}

// Публичная страница мастера: без email и телефона
public class PerformerPublicDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = null!;
    public string? Specialization { get; set; }
    public int? ExperienceYears { get; set; }
    public string? City { get; set; }
    public string? ServiceArea { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Bio { get; set; }
    public string? AvatarUrl { get; set; }
    public bool IsVerified { get; set; }
    public DateTime CreatedAt { get; set; }

    public decimal? Rating { get; set; }
    public int ReviewCount { get; set; }
    public int CompletedOrders { get; set; }
    public int ServicesCount { get; set; }
}

public class NotificationSettingsRequest
{
    public bool EmailNotifications { get; set; }
}

public class ChangePasswordRequest
{
    [Required]
    public string CurrentPassword { get; set; } = null!;

    [Required, MinLength(8), MaxLength(100)]
    public string NewPassword { get; set; } = null!;
}

public class DeleteAccountRequest
{
    // Пароль нужен, чтобы чужой человек с открытой вкладкой не смог удалить аккаунт
    [Required]
    public string Password { get; set; } = null!;
}
