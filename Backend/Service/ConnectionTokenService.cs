using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Service;

public sealed class ConnectionTokenService
{
    private readonly JwkService _jwkService;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _lifetimeSeconds;

    public ConnectionTokenService(JwkService jwkService, IConfiguration configuration)
    {
        _jwkService = jwkService;
        _issuer = configuration["ConnectionTokens:Issuer"] ?? "gameplay-backend";
        _audience = configuration["ConnectionTokens:Audience"] ?? "unity-dedicated-server";
        var lifetime = configuration["ConnectionTokens:LifetimeSeconds"] ?? "60";
        if (string.IsNullOrWhiteSpace(_issuer) || string.IsNullOrWhiteSpace(_audience) ||
            !int.TryParse(lifetime, out _lifetimeSeconds) || _lifetimeSeconds is < 1 or > 120)
            throw new InvalidOperationException("Connection token issuer and audience must be non-empty and LifetimeSeconds must be an integer from 1 to 120.");
    }

    // Only trusted matchmaking code should call this after authorizing the player/server assignment.
    public string CreateToken(string playerId, string matchId, DateTimeOffset? cutoff = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expiresAt = Math.Min(now + _lifetimeSeconds, cutoff?.ToUnixTimeSeconds() ?? long.MaxValue);
        if (expiresAt <= now) 
            throw new InvalidOperationException("Connection token cutoff time must be in the future.");
        var header = JwkService.Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT", kid = _jwkService.KeyId }));
        var payload = JwkService.Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = _issuer,
            aud = _audience,
            sub = playerId,
            match_id = matchId,
            purpose = "server_connect",
            jti = Guid.NewGuid().ToString(),
            iat = now,
            nbf = now,
            exp = expiresAt
        }));
        var signingInput = header + "." + payload;
        return signingInput + "." + JwkService.Encode(_jwkService.Sign(Encoding.ASCII.GetBytes(signingInput)));
    }
}
