namespace RestfulAPI.GameServerMatches.Views;

// Response shapes of the game server callbacks.

// Status: the match status after finalizing, lower case (e.g. inprogress, cancelled).
public sealed record FinalizeView(string Status);
