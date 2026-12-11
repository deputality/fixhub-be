using System.Net;
using System.Text.RegularExpressions;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

[Collection("api")]
public class AdminQuickActionsTests : IntegrationTestBase
{
    // приложение с включённым подтверждением почты: в основном Client оно выключено
    private readonly HttpClient _strict;

    public AdminQuickActionsTests(ApiFixture fixture) : base(fixture)
    {
        _strict = fixture.CreateStrictClient();
    }

    private async Task<(string Email, int Id)> RegisterWithEmailAsync(string role, string? email = null, HttpClient? client = null)
    {
        email ??= UniqueEmail(role.ToLowerInvariant());
        var response = await (client ?? Client).CallAsync(HttpMethod.Post, "/api/auth/register", new
        {
            email,
            password = Password,
            fullName = $"Test {role}",
            role
        });
        response.EnsureSuccessStatusCode();
        var auth = await response.ReadAsync<AuthResponse>();
        return (email, auth.User.Id);
    }

    private Task<HttpResponseMessage> LoginAsync(string email) =>
        Client.CallAsync(HttpMethod.Post, "/api/auth/login", new { email, password = Password });

    private async Task<List<AdminUserDto>> ListAsync(string admin, string query)
    {
        var response = await Client.CallAsync(HttpMethod.Get, $"/api/admin/users?pageSize=50&{query}", token: admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadAsync<PagedResult<AdminUserDto>>()).Items;
    }

    private async Task<List<AuditLogDto>> AuditFor(string admin, int targetId)
    {
        var response = await Client.CallAsync(HttpMethod.Get, "/api/admin/audit?pageSize=100", token: admin);
        var page = await response.ReadAsync<PagedResult<AuditLogDto>>();
        return page.Items.Where(a => a.TargetId == targetId && a.TargetType == "User").ToList();
    }

    [Fact]
    public async Task Block_reason_is_written_to_audit_log()
    {
        var admin = await LoginAdminAsync();
        var (_, id) = await RegisterWithEmailAsync("Client");

        var response = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/block",
            new { reason = "Спам в отзывах" }, admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await AuditFor(admin, id), a => a.Action == "user.block");
        Assert.Equal("Спам в отзывах", entry.Details);
    }

    [Fact]
    public async Task Unblock_reason_is_written_to_audit_log()
    {
        var admin = await LoginAdminAsync();
        var (_, id) = await RegisterWithEmailAsync("Client");
        await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/block", new { reason = "Спам" }, admin);

        var response = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/unblock",
            new { reason = "Разобрались" }, admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await AuditFor(admin, id), a => a.Action == "user.unblock");
        Assert.Equal("Разобрались", entry.Details);
    }

    [Fact]
    public async Task Unblock_does_not_bring_back_deleted_user()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client");
        await Client.CallAsync(HttpMethod.Delete, $"/api/admin/users/{id}", new { reason = "Нарушение" }, admin);

        var response = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/unblock", new { }, admin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Delete_requires_reason()
    {
        var admin = await LoginAdminAsync();
        var (_, id) = await RegisterWithEmailAsync("Client");

        var response = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/users/{id}", new { reason = "" }, admin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Soft_delete_closes_login_hides_from_list_and_can_be_restored()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client");

        var deleted = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/users/{id}",
            new { reason = "Фиктивный аккаунт" }, admin);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.True((await deleted.ReadAsync<AdminUserDto>()).IsDeleted);

        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(email)).StatusCode);
        Assert.DoesNotContain(await ListAsync(admin, $"search={email}"), u => u.Id == id);
        Assert.Contains(await ListAsync(admin, $"isDeleted=true&search={email}"), u => u.Id == id);

        var restored = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/restore", token: admin);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email)).StatusCode);

        var actions = (await AuditFor(admin, id)).Select(a => a.Action).ToList();
        Assert.Contains("user.delete", actions);
        Assert.Contains("user.restore", actions);
    }

    [Fact]
    public async Task Restore_keeps_user_blocked_if_he_was_blocked_before_deletion()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client");

        await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/block", token: admin);
        await Client.CallAsync(HttpMethod.Delete, $"/api/admin/users/{id}", new { reason = "Дубликат" }, admin);
        await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/restore", token: admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_be_deleted()
    {
        var admin = await LoginAdminAsync();
        var users = await ListAsync(admin, "role=Admin");
        var adminId = Assert.Single(users.Take(1)).Id;

        var response = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/users/{adminId}",
            new { reason = "Проверка" }, admin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Quick_filters_find_new_unconfirmed_and_blocked_users()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client", client: _strict);

        Assert.Contains(await ListAsync(admin, $"emailConfirmed=false&search={email}"), u => u.Id == id);
        Assert.Contains(await ListAsync(admin, $"registeredWithinHours=24&search={email}"), u => u.Id == id);
        Assert.DoesNotContain(await ListAsync(admin, $"isBlocked=true&search={email}"), u => u.Id == id);

        await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/block", token: admin);
        Assert.Contains(await ListAsync(admin, $"isBlocked=true&search={email}"), u => u.Id == id);
    }

    [Fact]
    public async Task Email_confirmation_link_confirms_the_address()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client", client: _strict);

        var mail = Assert.Single(Emails.To(email));
        var match = Regex.Match(mail.Body, @"/confirm-email\?token=([0-9a-f]+)");
        Assert.True(match.Success, "В письме нет ссылки подтверждения");

        var response = await _strict.CallAsync(HttpMethod.Post, "/api/auth/confirm-email", new { token = match.Groups[1].Value });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(await ListAsync(admin, $"emailConfirmed=true&search={email}"), u => u.Id == id);
    }

    [Fact]
    public async Task Email_confirmation_rejects_a_forged_token()
    {
        var (_, id) = await RegisterWithEmailAsync("Client");

        var response = await Client.CallAsync(HttpMethod.Post, "/api/auth/confirm-email",
            new { token = $"{id}.9999999999.deadbeef" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Meaningless_email_is_marked_suspicious()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Client", $"qqqqqqqq{Guid.NewGuid():N}@test.com");

        var found = Assert.Single(await ListAsync(admin, $"suspicious=true&search={email}"), u => u.Id == id);
        Assert.NotEmpty(found.SuspicionReasons);
    }

    [Fact]
    public async Task Rejecting_verification_needs_reason_and_removes_master_from_queue()
    {
        var admin = await LoginAdminAsync();
        var (email, id) = await RegisterWithEmailAsync("Performer");

        Assert.Contains(await ListAsync(admin, $"verificationPending=true&search={email}"), u => u.Id == id);

        var noReason = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/reject-verification",
            new { reason = "" }, admin);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var rejected = await Client.CallAsync(HttpMethod.Post, $"/api/admin/users/{id}/reject-verification",
            new { reason = "Документы нечитаемы" }, admin);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        Assert.DoesNotContain(await ListAsync(admin, $"verificationPending=true&search={email}"), u => u.Id == id);
    }
}
