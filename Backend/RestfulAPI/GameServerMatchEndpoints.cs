using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Services;

namespace RestfulAPI;

internal static class GameServerMatchEndpoints
{
    internal static void MapGameServerMatchEndpoints(this WebApplication app)
    {
        app.MapPost("/matches/{matchId:guid}/finalize", FinalizeAsync);
        app.MapPost("/matches/{matchId:guid}/players/{playerId:guid}/join", JoinAsync);
        app.MapPost("/matches/{matchId:guid}/players/{playerId:guid}/leave", LeaveAsync);
        app.MapPost("/matches/{matchId:guid}/complete", CompleteAsync);
        app.MapPost("/matches/{matchId:guid}/cancel", CancelAsync);
        app.MapPost("/matches/{matchId:guid}/heartbeat", HeartbeatAsync);
    }

    private static async Task<IResult> FinalizeAsync(Guid matchId, JsonElement body, HttpContext context,
        MatchLifecycleService service, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();

        // The dedicated Unity server wraps its roster in joinedPlayerIds.
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("joinedPlayerIds", out var roster))
            body = roster;
        if (body.ValueKind != JsonValueKind.Array)
            return Results.Problem(statusCode: 400, detail: "The joined player roster must be an array of IDs.");

        Guid[] joined;
        try
        {
            joined = body.Deserialize<Guid[]>()!;
        }
        catch (JsonException)
        {
            return Results.Problem(statusCode: 400, detail: "The joined player roster contains an invalid ID.");
        }

        try
        {
            var status = await service.FinalizeAsync(matchId, callbackKey, joined, cancellationToken);
            return Results.Ok(new { status = status.ToString().ToLowerInvariant() });
        }
        catch (MatchmakingException exception)
        {
            return CallbackProblem(context, exception);
        }
    }

    private static async Task<IResult> JoinAsync(Guid matchId, Guid playerId, HttpContext context,
        MatchLifecycleService service, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();

        try
        {
            await service.JoinAsync(matchId, playerId, callbackKey, cancellationToken);
            return Results.NoContent();
        }
        catch (MatchmakingException exception)
        {
            return CallbackProblem(context, exception);
        }
    }

    private static async Task<IResult> LeaveAsync(Guid matchId, Guid playerId, LeaveRequest body,
        HttpContext context, MatchLifecycleService service, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();

        try
        {
            await service.LeaveAsync(matchId, playerId, callbackKey, body.Reason, cancellationToken);
            return Results.NoContent();
        }
        catch (MatchmakingException exception)
        {
            return CallbackProblem(context, exception);
        }
    }

    private static async Task<IResult> CompleteAsync(Guid matchId, CompleteRequest body, HttpContext context,
        MatchLifecycleService service, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();

        try
        {
            await service.CompleteAsync(matchId, callbackKey, body.Results, cancellationToken);
            return Results.NoContent();
        }
        catch (MatchmakingException exception)
        {
            return CallbackProblem(context, exception);
        }
    }

    // Force-cancel from the Unity server before it exits on a crash path, unexpected shutdown or unrecoverable error.
    private static async Task<IResult> CancelAsync(Guid matchId, CancelRequest body, HttpContext context,
        MatchLifecycleService service, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();

        try
        {
            await service.CancelAsync(matchId, callbackKey, body.Reason, cancellationToken);
            return Results.NoContent();
        }
        catch (MatchmakingException exception)
        {
            return CallbackProblem(context, exception);
        }
    }

    private static string? ReadCallbackKey(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var authorization) &&
            authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(authorization.Parameter))
            return authorization.Parameter;

        context.Response.Headers.WWWAuthenticate = "Bearer";
        return null;
    }

    private static async Task<IResult> HeartbeatAsync(Guid matchId, HttpContext context,
        GameServerHeartbeatStore heartbeats, CancellationToken cancellationToken)
    {
        var callbackKey = ReadCallbackKey(context);
        if (callbackKey is null)
            return Results.Unauthorized();
        if (!Guid.TryParse(context.Request.Headers["X-Game-Server-Id"], out var serverId) || serverId == Guid.Empty)
            return Results.BadRequest();
        if (await heartbeats.RecordAsync(matchId, serverId, callbackKey, cancellationToken))
            return Results.NoContent();

        context.Response.Headers.WWWAuthenticate = "Bearer";
        return Results.Unauthorized();
    }

    private static IResult CallbackProblem(HttpContext context, MatchmakingException exception)
    {
        if (exception.StatusCode == StatusCodes.Status401Unauthorized)
            context.Response.Headers.WWWAuthenticate = "Bearer";
        return Results.Problem(statusCode: exception.StatusCode, detail: exception.Message);
    }

    private sealed record LeaveRequest(string? Reason);
    private sealed record CancelRequest(string? Reason);
    private sealed record CompleteRequest([property: JsonRequired] JsonElement? Results);
}
