using System.Security.Claims;
using RestfulAPI.Players.Views;
using Service.PlayerModule.Services;

namespace RestfulAPI.Players;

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

        group.MapPost("/initial", async (ClaimsPrincipal principal, PlayerService playerService, CancellationToken token) =>
        {
            var id = principal.FindFirstValue("sub")!;
            var name = principal.FindFirstValue("name")?.Trim();
            var player = await playerService.InitializePlayerAsync(id, name, token);
            return Results.Ok(player.ToView());
        });

        group.MapGet("/me", async (ClaimsPrincipal principal, PlayerService playerService, CancellationToken token) =>
        {
            // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
            var player = await playerService.GetRequiredPlayerAsync(principal.FindFirstValue("sub")!, token);
            return Results.Ok(player.ToView());
        });
    }
}
