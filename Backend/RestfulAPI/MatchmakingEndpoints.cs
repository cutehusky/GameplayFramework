using System.Security.Claims;
using Service;
using Service.MatchmakingModule.Services;
using Service.PlayerModule.Services;

namespace RestfulAPI;

internal static class MatchmakingEndpoints
{
    internal static void MapMatchmakingEndpoints(this WebApplication app)
    {
        var player = app.MapGroup("").RequireAuthorization();
        player.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            try
            {
                return await next(context);
            }
            catch (ServiceException exception)
            {
                return Results.Problem(statusCode: exception.StatusCode, detail: exception.Message);
            }
        });

        player.MapPost("/matchmaking/enqueue", async (EnqueueRequest body, ClaimsPrincipal principal,
            MatchmakingService service, PlayerService players, CancellationToken cancellationToken) =>
        {
            var playerId = await PlayerIdAsync(principal, players, cancellationToken);
            var ticketId = await service.EnqueueAsync(playerId, body.MatchData, cancellationToken);
            return Results.Ok(new { ticketId });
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
        players.GetRequiredPlayerIdAsync(principal.FindFirstValue("sub")!, cancellationToken);

    private sealed record EnqueueRequest(Dictionary<string, string>? MatchData);
}
