namespace RestfulAPI.Matchmaking.Dtos;

// Request bodies of the matchmaking endpoints.

// MatchData: free-form key/values used by the queue selector (e.g. mode, region).
public sealed record EnqueueRequest(Dictionary<string, string>? MatchData);
