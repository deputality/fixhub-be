namespace FixHub.Api.Common;

// Значения из репозитория годятся только для разработки
public static class DefaultSecrets
{
    private const string JwtKey = "fixhub-super-secret-key-change-me-0123456789";
    private const string AdminPassword = "Admin12345";

    public static void CheckJwtKey(string key)
    {
        if (key == JwtKey || key.Length < 32)
            throw new InvalidOperationException(
                "Задайте свой Jwt:Key (переменная JWT_KEY), не короче 32 символов");
    }

    public static void CheckAdminPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password == AdminPassword)
            throw new InvalidOperationException(
                "Задайте свой Admin:Password (переменная ADMIN_PASSWORD)");
    }
}
