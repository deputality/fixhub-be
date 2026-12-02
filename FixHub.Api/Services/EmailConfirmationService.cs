using System.Security.Cryptography;
using System.Text;
using FixHub.Api.Data;
using FixHub.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace FixHub.Api.Services;

// Подтверждение почты: письмо со ссылкой, одноразовый токен (в базе только его хэш), срок жизни 24 часа
public class EmailConfirmationService
{
    public const int ResendCooldownSeconds = 60;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private readonly AppDbContext _db;
    private readonly IEmailSender _email;
    private readonly IConfiguration _config;
    private readonly ILogger<EmailConfirmationService> _logger;

    public EmailConfirmationService(
        AppDbContext db,
        IEmailSender email,
        IConfiguration config,
        ILogger<EmailConfirmationService> logger)
    {
        _db = db;
        _email = email;
        _config = config;
        _logger = logger;
    }

    // Auth:RequireEmailConfirmation = false отключает требование (удобно для разработки без почты)
    public bool Required => _config.GetValue("Auth:RequireEmailConfirmation", true);

    // Выпускает новую ссылку (прежняя перестаёт работать) и отправляет письмо.
    // false: письмо уходило меньше минуты назад. force пропускает эту паузу (первое письмо при регистрации).
    // Пользователь должен быть отслеживаемой сущностью контекста.
    public async Task<bool> SendAsync(User user, bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && user.EmailConfirmationSentAt > now.AddSeconds(-ResendCooldownSeconds))
            return false;

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        user.EmailConfirmationTokenHash = HashToken(token);
        user.EmailConfirmationSentAt = now;
        await _db.SaveChangesAsync();

        var baseUrl = (_config["App:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var link = $"{baseUrl}/confirm-email?token={token}";
        var name = user.FullName.Split(' ')[0];

        try
        {
            await _email.SendAsync(user.Email, "FixHub: подтвердите почту",
                $"Здравствуйте, {name}!\n\n" +
                "Чтобы пользоваться FixHub (заказывать услуги и публиковать свои), подтвердите адрес почты. " +
                "Ссылка действует 24 часа:\n" +
                $"{link}\n\n" +
                "Если вы не регистрировались на FixHub, просто проигнорируйте это письмо.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Не удалось отправить письмо подтверждения пользователю {UserId}", user.Id);
        }

        return true;
    }

    // Подтверждает почту по токену из ссылки. false: ссылка неверная, устарела или уже использована
    public async Task<bool> ConfirmAsync(string token)
    {
        var hash = HashToken(token);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.EmailConfirmationTokenHash == hash);

        if (user == null || user.EmailConfirmationSentAt == null
            || user.EmailConfirmationSentAt < DateTime.UtcNow - Lifetime)
            return false;

        user.EmailConfirmed = true;
        user.EmailConfirmationTokenHash = null;
        await _db.SaveChangesAsync();

        _logger.LogInformation("Почта пользователя {UserId} подтверждена", user.Id);
        return true;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
