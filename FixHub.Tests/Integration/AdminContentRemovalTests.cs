using System.Net;
using FixHub.Api.DTOs;
using Xunit;

namespace FixHub.Tests.Integration;

[Collection("api")]
public class AdminContentRemovalTests : IntegrationTestBase
{
    public AdminContentRemovalTests(ApiFixture fixture) : base(fixture)
    {
    }

    // Выполненный заказ; возвращает мастера, клиента, заказ
    private async Task<(string Performer, string Client, OrderDto Order)> CompletedOrderAsync()
    {
        var categoryId = await CreateCategoryAsync();
        var (performer, _) = await RegisterAsync("Performer");
        var service = await CreateServiceAsync(performer, categoryId);
        var (client, _) = await RegisterAsync("Client");

        Assert.Equal(HttpStatusCode.OK, (await AddToCartAsync(client, service.Id)).StatusCode);
        var checkout = await CheckoutAsync(client);
        var order = Assert.Single(await checkout.ReadAsync<List<OrderDto>>());

        foreach (var action in new[] { "confirm", "start", "complete" })
            Assert.Equal(HttpStatusCode.OK, (await OrderActionAsync(performer, order.Id, action)).StatusCode);

        return (performer, client, order);
    }

    [Fact]
    public async Task Admin_deletes_review_and_client_can_review_again()
    {
        var admin = await LoginAdminAsync();
        var (performer, client, order) = await CompletedOrderAsync();
        var itemId = Assert.Single(order.Items).Id;

        var created = await Client.CallAsync(HttpMethod.Post, "/api/reviews",
            new { orderItemId = itemId, rating = 1, text = "Оскорбительный текст" }, client);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var review = await created.ReadAsync<ReviewDto>();

        // причина обязательна
        var noReason = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}", new { reason = "" }, admin);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        // не-админ не может
        var forbidden = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}",
            new { reason = "Оскорбления" }, client);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var deleted = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}",
            new { reason = "Оскорбления" }, admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var again = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}",
            new { reason = "Оскорбления" }, admin);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        // место свободно: клиент может оставить отзыв заново
        var retry = await Client.CallAsync(HttpMethod.Post, "/api/reviews",
            new { orderItemId = itemId, rating = 4, text = "Нормально" }, client);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Admin_deletes_performer_reply()
    {
        var admin = await LoginAdminAsync();
        var (performer, client, order) = await CompletedOrderAsync();
        var itemId = Assert.Single(order.Items).Id;

        var review = await (await Client.CallAsync(HttpMethod.Post, "/api/reviews",
            new { orderItemId = itemId, rating = 5, text = "Хорошо" }, client)).ReadAsync<ReviewDto>();

        var noReply = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}/reply",
            new { reason = "Нет ответа" }, admin);
        Assert.Equal(HttpStatusCode.Conflict, noReply.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Client.CallAsync(HttpMethod.Post,
            $"/api/performer/reviews/{review.Id}/reply", new { text = "Спасибо!" }, performer)).StatusCode);

        var response = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/reviews/{review.Id}/reply",
            new { reason = "Грубость" }, admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await response.ReadAsync<ReviewDto>()).ReplyText);
    }

    [Fact]
    public async Task Admin_deletes_chat_message()
    {
        var admin = await LoginAdminAsync();
        var (performer, client, order) = await CompletedOrderAsync();

        var sent = await Client.CallAsync(HttpMethod.Post, $"/api/orders/{order.Id}/messages",
            new { text = "Нехорошее сообщение" }, client);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var message = await sent.ReadAsync<OrderMessageDto>();

        var chat = await Client.CallAsync(HttpMethod.Get, $"/api/admin/chats/{order.Id}", token: admin);
        Assert.Equal(HttpStatusCode.OK, chat.StatusCode);
        Assert.Contains((await chat.ReadAsync<AdminChatDetailDto>()).Messages, m => m.Id == message.Id);

        var deleted = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/messages/{message.Id}",
            new { reason = "Нарушение правил" }, admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var history = await Client.CallAsync(HttpMethod.Get, $"/api/orders/{order.Id}/messages", token: performer);
        Assert.DoesNotContain(await history.ReadAsync<List<OrderMessageDto>>(), m => m.Id == message.Id);
    }

    [Fact]
    public async Task Admin_sees_chat_in_list_and_deletes_whole_chat()
    {
        var admin = await LoginAdminAsync();
        var (performer, client, order) = await CompletedOrderAsync();

        await Client.CallAsync(HttpMethod.Post, $"/api/orders/{order.Id}/messages", new { text = "Первое" }, client);
        await Client.CallAsync(HttpMethod.Post, $"/api/orders/{order.Id}/messages", new { text = "Второе" }, performer);

        var list = await Client.CallAsync(HttpMethod.Get, "/api/admin/chats?search=" + order.Id, token: admin);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var chat = Assert.Single((await list.ReadAsync<PagedResult<AdminChatDto>>()).Items, c => c.OrderId == order.Id);
        Assert.Equal(2, chat.MessagesCount);
        Assert.Equal("Второе", chat.LastMessageText);

        var deleted = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/chats/{order.Id}",
            new { reason = "Нарушение правил" }, admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var history = await Client.CallAsync(HttpMethod.Get, $"/api/orders/{order.Id}/messages", token: client);
        Assert.Empty(await history.ReadAsync<List<OrderMessageDto>>());

        var again = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/chats/{order.Id}",
            new { reason = "Нарушение правил" }, admin);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Admin_deletes_complaint()
    {
        var admin = await LoginAdminAsync();
        var (client, _) = await RegisterAsync("Client");
        var (_, performerId) = await RegisterAsync("Performer");

        Assert.Equal(HttpStatusCode.NoContent, (await Client.CallAsync(HttpMethod.Post, "/api/complaints",
            new { kind = "Performer", targetId = performerId, reason = "spam" }, client)).StatusCode);

        var list = await (await Client.CallAsync(HttpMethod.Get, "/api/admin/complaints?pageSize=100", token: admin))
            .ReadAsync<PagedResult<ComplaintDto>>();
        var complaint = list.Items.First(c => c.PerformerId == performerId);

        var deleted = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/complaints/{complaint.Id}",
            new { reason = "Спам" }, admin);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var again = await Client.CallAsync(HttpMethod.Delete, $"/api/admin/complaints/{complaint.Id}",
            new { reason = "Спам" }, admin);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }
}
