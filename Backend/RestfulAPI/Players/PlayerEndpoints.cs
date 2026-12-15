using System.Security.Claims;
using RestfulAPI.Players.Views;
using Service.PlayerModule.Dtos;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Services;
using Service.PlayerModule.Views;

namespace RestfulAPI.Players;

internal static class PlayerEndpoints
{
    internal sealed record BatchRequest(Guid[] PlayerIds);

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
            return Results.Ok(player);
        });

        group.MapGet("/me/profile", async (ClaimsPrincipal principal, PlayerService playerService, CancellationToken token) =>
        {
            // The JWT subject is the auth id; Player.Id is the gameplay id used by matchmaking.
            var player = await playerService.GetRequiredPlayerAsync(principal.FindFirstValue("sub")!, token);
            return Results.Ok(player);
        });

        group.MapPatch("/me/profile", async (UpdatePlayerProfiles request, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            await playerService.UpdateProfileAsync(principal.FindFirstValue("sub")!, request, token);
            return Results.NoContent();
        });

        group.MapGet("/me/settings", async (ClaimsPrincipal principal, PlayerService playerService,
            CancellationToken token) =>
        {
            var settings = await playerService.GetSettingsAsync(principal.FindFirstValue("sub")!, token);
            return Results.Ok(settings);
        });

        group.MapPatch("/me/settings", async (UpdatePlayerSettings request, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            await playerService.UpdateSettingsAsync(principal.FindFirstValue("sub")!, request, token);
            return Results.NoContent();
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

        // ?q= accepts name terms or fragments (at least 2 characters) or a player ID.
        // ?status=Active (default) or Banned. Results exclude the caller and flag blocks in either direction.
        group.MapGet("/", async (string? q, string? cursor, int? limit, PlayerStatus? status, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            var page = await playerService.SearchPlayersAsync(principal.FindFirstValue("sub")!, q, cursor, limit,
                token, status ?? PlayerStatus.Active);
            return Results.Ok(page.ToView(item => item.ToSearchView()));
        });

        group.MapPost("/batch", async (BatchRequest request, ClaimsPrincipal principal,
            PlayerService playerService, CancellationToken token) =>
        {
            var players = await playerService.GetPlayersAsync(principal.FindFirstValue("sub")!, request.PlayerIds, token);
            return Results.Ok(players.Select(p => p.ToSearchView()));
        });

        // Another player's public profile (name, avatar, background).
        group.MapGet("/{playerId:guid}/profile", async (Guid playerId, PlayerService playerService, CancellationToken token) =>
        {
            var player = await playerService.GetRequiredPlayerAsync(playerId, token);
            return Results.Ok(player);
        });
    }
}
