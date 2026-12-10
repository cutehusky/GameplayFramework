using System.Security.Claims;
using RestfulAPI.Players.Views;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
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

        group.MapPatch("/me", async (UpdatePlayerRequest request, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            var player = await playerService.UpdateProfileAsync(principal.FindFirstValue("sub")!,
                request.Name, request.AvatarId, request.BackgroundId, token);
            return Results.Ok(player.ToView());
        });

        // The avatars and backgrounds the caller may pick (IUserProfilePolicy), plus the name length limits.
        group.MapGet("/appearances", async (ClaimsPrincipal principal, PlayerService playerService,
            IUserProfilePolicy profilePolicy, CancellationToken token) =>
        {
            var player = await playerService.GetRequiredPlayerAsync(principal.FindFirstValue("sub")!, token);
            return Results.Ok(new PlayerAppearanceView(
                profilePolicy.GetAllAvatars(player.Id), profilePolicy.GetAllBackgrounds(player.Id),
                profilePolicy.DefaultAvatar, profilePolicy.DefaultBackground,
                PlayerModelLimits.NameMinLength, PlayerModelLimits.NameMaxLength));
        });

        // Another player's public profile (name, avatar, background).
        group.MapGet("/{playerId:guid}", async (Guid playerId, PlayerService playerService, CancellationToken token) =>
        {
            var player = await playerService.GetRequiredPlayerAsync(playerId, token);
            return Results.Ok(player.ToView());
        });
    }
}
