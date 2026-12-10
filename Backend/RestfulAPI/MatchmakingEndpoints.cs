using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Service;
using Service.MatchmakingModule.Models;
using Service.MatchmakingModule.Services;
using Service.MatchmakingModule.Types;
using Service.PlayerModule.Repositories;

namespace RestfulAPI;

internal static class MatchmakingEndpoints
{
    internal static void MapMatchmakingEndpoints(this WebApplication app)
    {
        var player = app.MapGroup("").RequireAuthorization();
        player.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            try { return await next(context); }
            catch (MatchmakingException exception)
            {
                return Results.Problem(statusCode: exception.StatusCode, detail: exception.Message);
            }
        });

        player.MapPost("/matchmaking/enqueue", async (EnqueueRequest body, ClaimsPrincipal principal,
            MatchmakingService service, IPlayerRepository players, AppDbContext db,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            // A player still Pending/Joined in a match would make any new match fail to persist
            // (IX_MatchingPlayer_ActivePlayerId), timing it out for everyone in it.
            if (await db.Set<MatchingPlayer>().AnyAsync(member => member.PlayerId == playerId &&
                    (member.Status == MatchingPlayerStatus.Pending || member.Status == MatchingPlayerStatus.Joined),
                    cancellationToken))
                throw new MatchmakingException(409, "The player is still in an active match. Rejoin or leave it first.");
            var ticketId = await service.EnqueueAsync(playerId, body.MatchData, cancellationToken);
            return Results.Ok(new { ticketId });
        });

        player.MapGet("/matchmaking/{ticketId:guid}", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, IPlayerRepository players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            var view = await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken);
            var pending = view.Status != "cancel" && view.MatchInfo?.ConnectToken is null &&
                view.MatchInfo?.Status is not (RedisMatchStatus.InProgress or RedisMatchStatus.Completed or RedisMatchStatus.Cancelled);
            return Results.Json(view, statusCode: pending ? StatusCodes.Status202Accepted : StatusCodes.Status200OK);
        });

        player.MapPost("/matchmake/{ticketId:guid}/confirm", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, IPlayerRepository players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            await service.ConfirmTicketAsync(playerId, ticketId, cancellationToken);
            return Results.Ok(await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken));
        });

        player.MapPost("/matchmake/{ticketId:guid}/cancel", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, IPlayerRepository players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            await service.CancelTicketAsync(playerId, ticketId, cancellationToken);
            return Results.Ok(await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken));
        });
    }

    // Tickets, rosters and connection-token subjects use Player.Id, not the auth subject.
    private static async Task<Guid> PlayerIdAsync(ClaimsPrincipal principal, IPlayerRepository players,
        CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(principal.FindFirstValue("sub")!, cancellationToken);
        return player?.Id ?? throw new MatchmakingException(409, "Initialize the player profile before matchmaking.");
    }

    private sealed record EnqueueRequest(Dictionary<string, string>? MatchData);
}
