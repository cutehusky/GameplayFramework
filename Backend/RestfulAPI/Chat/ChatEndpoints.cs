using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using RestfulAPI.Chat.Dtos;
using RestfulAPI.Chat.Views;
using Service.ChatModule.Models;
using Service.ChatModule.Services;
using Service.PlayerModule.Services;

namespace RestfulAPI.Chat;

// Chat rooms and messages. All routes need a GoTrue token and an active player. A room the caller can't see
// (not one of the two players of a direct room, not a member of the group) is a 404.
// Errors are ChatException/ServiceException, turned into problem responses by ServiceExceptionHandler.
internal static class ChatEndpoints
{
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    internal static void MapChatEndpoints(this WebApplication app)
    {
        var chat = app.MapGroup("/chat").RequireAuthorization().AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        // The caller's direct and group rooms, most recently active first. Paged with ?limit=&cursor= (PageView).
        chat.MapGet("/rooms", async (ClaimsPrincipal principal, string? cursor, int? limit,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetJoinedChatRoomsAsync(playerId, cursor, limit, token);
            return Results.Ok(page.ToView(room => room.ToView(playerId)));
        });

        // Opens the direct room with another player: 201 when created, 200 when it already existed.
        // 403 when either player blocked the other or the player only accepts messages from friends.
        chat.MapPost("/rooms/direct", async (ClaimsPrincipal principal, CreateDirectRoomBody body,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var (roomId, created) = await service.CreateDirectMessageRoomAsync(playerId, body.PlayerId, token);
            return created
                ? Results.Created($"/chat/rooms/{roomId:D}", new { id = roomId })
                : Results.Ok(new { id = roomId });
        });

        // The existing direct room with another player, without creating one: 404 when there is none (POST
        // /rooms/direct creates it). Still returned while either player blocks the other (active: false).
        chat.MapGet("/rooms/direct/{targetId:guid}", async (ClaimsPrincipal principal, Guid targetId,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var room = await service.GetDirectMessageRoomAsync(playerId, targetId, token);
            return Results.Ok(room.ToView(playerId));
        });

        // The chat room of a group the caller is a member of; 404 for other groups.
        chat.MapGet("/rooms/group/{groupId:guid}", async (ClaimsPrincipal principal, Guid groupId,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var room = await service.GetGroupRoomAsync(playerId, groupId, token);
            return Results.Ok(room.ToView(playerId));
        });

        chat.MapGet("/rooms/{roomId:guid}", async (ClaimsPrincipal principal, Guid roomId,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var room = await service.GetChatRoomAsync(playerId, roomId, token);
            return Results.Ok(room.ToView(playerId));
        });

        // The cursor is a SeqId. Use forward=true for ascending catch-up.
        chat.MapGet("/rooms/{roomId:guid}/messages", async (ClaimsPrincipal principal, Guid roomId,
            string? cursor, int? limit, bool? forward, PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var page = await service.GetChatMessagesAsync(playerId, roomId, cursor, limit, token, forward ?? false);
            return Results.Ok(page.ToView(message => message.ToView()));
        });

        chat.MapGet("/rooms/{roomId:guid}/events", async (HttpContext context, Guid roomId,
            PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(context.User, players, token);
            await service.AuthorizeMessageReadAsync(playerId, roomId, token);
            await foreach (var update in service.ListenAsync(playerId, roomId, token))
            {
                if (!context.Response.HasStarted)
                {
                    context.Response.ContentType = "text/event-stream";
                    context.Response.Headers["X-Accel-Buffering"] = "no";
                    context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
                }
                var payload = JsonSerializer.Serialize(new
                {
                    update.Kind,
                    Message = update.Message?.ToView(update.SenderName),
                    update.LastSeqId,
                    update.PlayerId,
                    update.GroupId,
                }, EventJson);
                await context.Response.WriteAsync($"data: {payload}\n\n", token);
                await context.Response.Body.FlushAsync(token);
            }
        });

        // 409 when the room is closed (the two players of a direct room block each other).
        chat.MapPost("/rooms/{roomId:guid}/messages", async (ClaimsPrincipal principal, Guid roomId,
            SendMessageBody body, PlayerService players, ChatService service, CancellationToken token) =>
        {
            var contentType = ChatQuery.ParseContentType(body.ContentType);
            var playerId = await PlayerIdAsync(principal, players, token);
            var sent = await service.SendMessageAsync(playerId, roomId, contentType, body.Content, token);
            return Results.Created($"/chat/rooms/{roomId:D}/messages/{sent.Id:D}",
                new { id = sent.Id, sentAt = Timestamps.UnixMs(sent.Timestamp), seqId = sent.SeqId });
        });

        // The sender only.
        chat.MapPatch("/rooms/{roomId:guid}/messages/{messageId:guid}", async (ClaimsPrincipal principal,
            Guid roomId, Guid messageId, EditMessageBody body, PlayerService players, ChatService service,
            CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            var edited = await service.EditMessageAsync(playerId, roomId, messageId, MessageContentType.Text,
                body.Content, token);
            return Results.Ok(new { id = edited.Id, editedAt = Timestamps.UnixMs(edited.EditedAt) });
        });

        // The sender only. The message stays in the history as deleted.
        chat.MapDelete("/rooms/{roomId:guid}/messages/{messageId:guid}", async (ClaimsPrincipal principal,
            Guid roomId, Guid messageId, PlayerService players, ChatService service, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, players, token);
            await service.DeleteMessageAsync(playerId, roomId, messageId, token);
            return Results.NoContent();
        });
    }

    // Player.Id of the caller; 404 before POST /players/initial, 403 when banned.
    private static Task<Guid> PlayerIdAsync(ClaimsPrincipal principal, PlayerService players, CancellationToken token) =>
        players.GetRequiredActivePlayerIdAsync(principal.FindFirstValue("sub")!, token);
}
