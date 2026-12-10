using System.Security.Claims;
using RestfulAPI.Matchmaking.Dtos;
using RestfulAPI.Matchmaking.Views;
using Service;
using Service.MatchmakingModule.Services;
using Service.PlayerModule.Services;

namespace RestfulAPI.Matchmaking;

internal static class MatchmakingEndpoints
{
    internal static void MapMatchmakingEndpoints(this WebApplication app)
    {
        var player = app.MapGroup("").RequireAuthorization();
        // Errors (ServiceException) are handled by the global ServiceExceptionHandler.
        player.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        player.MapPost("/matchmaking/enqueue", async (EnqueueRequest body, ClaimsPrincipal principal,
            MatchmakingService service, PlayerService players, CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            var ticketId = await service.EnqueueAsync(playerId, body.MatchData, cancellationToken);
            return Results.Ok(new EnqueueView(ticketId));
        });

        player.MapGet("/matchmaking/{ticketId:guid}", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, PlayerService players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            var view = await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken);
            return Results.Json(view, statusCode: view.Pending ? StatusCodes.Status202Accepted : StatusCodes.Status200OK);
        });

        player.MapPost("/matchmake/{ticketId:guid}/confirm", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, PlayerService players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            await service.ConfirmTicketAsync(playerId, ticketId, cancellationToken);
            return Results.Ok(await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken));
        });

        player.MapPost("/matchmake/{ticketId:guid}/cancel", async (Guid ticketId, ClaimsPrincipal principal,
            MatchmakingService service, PlayerService players, ConnectionTokenService tokens,
            CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            await service.CancelTicketAsync(playerId, ticketId, cancellationToken);
            return Results.Ok(await service.PollTicketAsync(playerId, ticketId, tokens, cancellationToken));
        });
    }

    private static Task<Guid> PlayerIdAsync(ClaimsPrincipal principal, PlayerService players,
        CancellationToken cancellationToken) =>
        players.GetRequiredActivePlayerIdAsync(principal.FindFirstValue("sub")!, cancellationToken);
}
