namespace Service.MatchmakingModule.Types;

// Player-facing match view. The endpoint is exposed only as the stored gameServerIp/gameServerPort.
public sealed record MatchInfo : MatchRecord {
    // includeServer: only a confirmed ticket may see the game server endpoint and a connection token.
    public MatchInfo(MatchRecord match, string? connectToken, bool includeServer) : base(match)
    {
        ConnectToken = connectToken;
        if (!includeServer || match.Status == RedisMatchStatus.Cancelled)
        {
            GameServerIp = null;
            GameServerPort = null;
            ConnectToken = null;
        }
    }

    public string? ConnectToken { get; }
};
