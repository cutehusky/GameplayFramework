using System.Text.Json;
using System.Text.Json.Serialization;

namespace RestfulAPI.GameServerMatches.Dtos;

// Request bodies of the game server callbacks. Finalize takes a raw JSON roster (an array of player ids,
// or { "joinedPlayerIds": [...] }), parsed in the endpoint.

public sealed record LeaveRequest(string? Reason);

public sealed record CancelRequest(string? Reason);

// Results must be present but may be null.
public sealed record CompleteRequest([property: JsonRequired] JsonElement? Results);
