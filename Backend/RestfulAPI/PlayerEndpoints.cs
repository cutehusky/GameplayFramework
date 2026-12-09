using System.Security.Claims;
using Service.PlayerModule.Repositories;

namespace RestfulAPI;

internal static class PlayerEndpoints
{
    internal static void MapPlayerEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/players").RequireAuthorization();
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/initial", async (ClaimsPrincipal principal, IPlayerRepository players, CancellationToken token) =>
        {
            var id = principal.FindFirstValue("sub")!;
            var name = principal.FindFirstValue("name")?.Trim();
            var player = await players.InitializeAsync(id, name, token);
            return Results.Ok(new { player.Id, player.Name });
        });

        group.MapGet("/me", async (ClaimsPrincipal principal, IPlayerRepository players, CancellationToken token) =>
        {
            // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
            var player = await players.FindByAuthIdAsync(principal.FindFirstValue("sub")!, token);
            return player is null ? Results.NotFound() : Results.Ok(new { player.Id, player.Name });
        });
    }
}
