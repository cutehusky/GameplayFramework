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

        // ?q= is part of a name (at least 2 characters, case-insensitive) or a whole player ID. Active players by
        // name, without the caller and players blocked either way. Paged with ?limit=&cursor= (PageView).
        group.MapGet("/", async (string? q, string? cursor, int? limit, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            var page = await playerService.SearchPlayersAsync(principal.FindFirstValue("sub")!, q, cursor, limit,
                token);
            return Results.Ok(page.ToView(item => item.Player.ToSearchView(item.IsFriend)));
        });

        // Another player's public profile (name, avatar, background).
        group.MapGet("/{playerId:guid}", async (Guid playerId, PlayerService playerService, CancellationToken token) =>
        {
            var player = await playerService.GetRequiredPlayerAsync(playerId, token);
            return Results.Ok(player.ToView());
        });
    }
}
