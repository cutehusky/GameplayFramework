using System.Security.Claims;
using Service.PlayerModule.Services;
using Service.Shared;
using Service.SocialModule.Services;
using RestfulAPI.Friends.Dtos;
using RestfulAPI.Friends.Views;

namespace RestfulAPI.Friends;

// Friends, friend requests and blocks. All routes need a GoTrue token and an active (not banned) player.
// Errors are FriendException/ServiceException, turned into problem responses by ServiceExceptionHandler.
internal static class FriendEndpoints
{
    internal static void MapFriendEndpoints(this WebApplication app)
    {
        var friends = app.MapGroup("/friends").RequireAuthorization().AddEndpointFilter(NoStore);
        var blocks = app.MapGroup("/blocks").RequireAuthorization().AddEndpointFilter(NoStore);
        var players = app.MapGroup("/players").RequireAuthorization().AddEndpointFilter(NoStore);

        // Friend requests.
        friends.MapPost("/requests", async (ClaimsPrincipal principal, FriendRequestBody body,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            var requestId = await friendService.CreateFriendRequestAsync(playerId, body.ReceiverId, body.Message, token);
            return Results.Created($"/friends/requests/{requestId:D}", new { id = requestId });
        });

        // ?direction=received|sent (default received), ?status=pending|accepted|rejected|cancelled|all (default pending).
        // ?sort=newest (default) or oldest; ?limit=&cursor= page it (PageView).
        friends.MapGet("/requests", async (ClaimsPrincipal principal, string? direction, string? status,
            string? sort, string? cursor, int? limit, PlayerService playerService, FriendService friendService,
            CancellationToken token) =>
        {
            var filter = FriendQuery.ParseFilter(status);
            var dir = FriendQuery.ParseDirection(direction);
            var order = SortOrder.Parse<FriendRequestSort>(sort);
            var playerId = await PlayerIdAsync(principal, playerService, token);
            var page = await friendService.GetSelfFriendRequestsAsync(playerId, filter, dir, order, cursor, limit, token);
            return Results.Ok(page.ToView(request => request.ToView()));
        });

        friends.MapPost("/requests/{requestId:guid}/accept", async (ClaimsPrincipal principal, Guid requestId,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.AcceptFriendRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });

        friends.MapPost("/requests/{requestId:guid}/reject", async (ClaimsPrincipal principal, Guid requestId,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.RejectFriendRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });

        friends.MapPost("/requests/{requestId:guid}/cancel", async (ClaimsPrincipal principal, Guid requestId,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.CancelFriendRequestAsync(playerId, requestId, token);
            return Results.NoContent();
        });

        // Friends; ?sort=name (default) or recent (most recently befriended first); ?limit=&cursor= page it.
        friends.MapGet("/", async (ClaimsPrincipal principal, string? sort, string? cursor, int? limit,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var order = SortOrder.Parse<FriendSort>(sort);
            var playerId = await PlayerIdAsync(principal, playerService, token);
            var page = await friendService.GetSelfFriendsAsync(playerId, order, cursor, limit, token);
            return Results.Ok(page.ToView(friend => friend.ToView(playerId, withOwnerNote: true)));
        });

        friends.MapDelete("/{friendId:guid}", async (ClaimsPrincipal principal, Guid friendId,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.RemoveFriendAsync(playerId, friendId, token);
            return Results.NoContent();
        });

        // The caller's private note about a friend; the friend never sees it. Empty or null clears it.
        friends.MapPut("/{friendId:guid}/note", async (ClaimsPrincipal principal, Guid friendId, FriendNoteBody body,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.SetFriendNoteAsync(playerId, friendId, body.Note, token);
            return Results.NoContent();
        });

        // Another player's friends (?sort= as for /friends); 403 if either side has blocked the other. Paged.
        players.MapGet("/{targetId:guid}/friends", async (ClaimsPrincipal principal, Guid targetId,
            string? sort, string? cursor, int? limit, PlayerService playerService, FriendService friendService,
            CancellationToken token) =>
        {
            var order = SortOrder.Parse<FriendSort>(sort);
            var playerId = await PlayerIdAsync(principal, playerService, token);
            var page = await friendService.GetFriendsByPlayerIdAsync(playerId, targetId, order, cursor, limit,
                token);
            return Results.Ok(page.ToView(friend => friend.ToView(targetId, withOwnerNote: false)));
        });

        // Blocks. Blocking also removes the friendship and any pending request between the two players.
        // ?sort=recent (most recently blocked first, default) or name. Paged (PageView).
        blocks.MapGet("/", async (ClaimsPrincipal principal, string? sort, string? cursor, int? limit,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var order = SortOrder.Parse<BlockSort>(sort);
            var playerId = await PlayerIdAsync(principal, playerService, token);
            var page = await friendService.GetBlacklistAsync(playerId, order, cursor, limit, token);
            return Results.Ok(page.ToView(entry => entry.ToView()));
        });

        blocks.MapPost("/", async (ClaimsPrincipal principal, BlockBody body,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.AddBlacklistEntryAsync(playerId, body.PlayerId, token);
            return Results.NoContent();
        });

        blocks.MapDelete("/{blockedId:guid}", async (ClaimsPrincipal principal, Guid blockedId,
            PlayerService playerService, FriendService friendService, CancellationToken token) =>
        {
            var playerId = await PlayerIdAsync(principal, playerService, token);
            await friendService.RemoveBlacklistEntryAsync(playerId, blockedId, token);
            return Results.NoContent();
        });
    }

    private static async ValueTask<object?> NoStore(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }

    // Player.Id of the caller; 404 before POST /players/initial, 403 when banned.
    private static Task<Guid> PlayerIdAsync(ClaimsPrincipal principal, PlayerService players, CancellationToken token) =>
        players.GetRequiredActivePlayerIdAsync(principal.FindFirstValue("sub")!, token);
}
