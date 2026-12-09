using System.ComponentModel.DataAnnotations;
using FixHub.Api.Common;
using FixHub.Api.Models;

namespace FixHub.Api.DTOs;

public class RegisterRequest
{
    // для новых аккаунтов адрес проверяется строже, чем [EmailAddress]: только латиница
    [Required, StrictEmail, MaxLength(256)]
    public string Email { get; set; } = null!;

    [Required, MinLength(8), MaxLength(100)]
    public string Password { get; set; } = null!;

    [Required, MaxLength(200)]
    public string FullName { get; set; } = null!;

    [MaxLength(30)]
    public string? Phone { get; set; }

    [Required]
    public UserRole Role { get; set; }
}

public class LoginRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = null!;

    [Required, MaxLength(100)]
    public string Password { get; set; } = null!;
}

public class GoogleLoginRequest
{
    // access token, полученный на фронте через Google Identity Services
    [Required]
    public string AccessToken { get; set; } = null!;

    // роль нужна только при первой регистрации; если не передана, будет Client
    public UserRole? Role { get; set; }
}

public class ForgotPasswordRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = null!;
}

public class ResetPasswordRequest
{
    [Required, MaxLength(200)]
    public string Token { get; set; } = null!;

    [Required, MinLength(8), MaxLength(100)]
    public string NewPassword { get; set; } = null!;
}

public class ConfirmEmailRequest
{
    // токен из ссылки в письме
    [Required, MaxLength(200)]
    public string Token { get; set; } = null!;
}

public class UserDto
{
    public int Id { get; set; }
    public string Email { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Phone { get; set; }
    public string Role { get; set; } = null!;
    public bool EmailConfirmed { get; set; }
}

public class AuthResponse
{
    public string Token { get; set; } = null!;
    public DateTime ExpiresAt { get; set; }
    public UserDto User { get; set; } = null!;
}