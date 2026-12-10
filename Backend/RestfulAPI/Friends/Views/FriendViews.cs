using Service.SocialModule.Models;
using static RestfulAPI.Timestamps;

namespace RestfulAPI.Friends.Views;

// Response shapes of the friend endpoints. Timestamps are Unix milliseconds.

public sealed record FriendRequestView(
    Guid Id,
    Guid RequesterId,
    string RequesterName,
    Guid ReceiverId,
    string ReceiverName,
    string? Message,
    // pending, accepted, rejected or cancelled.
    string Status,
    long CreatedAt,
    long? AcceptedAt,
    long? RejectedAt,
    long? CancelledAt);

// A friendship seen from one player: PlayerId and Name are the other side. Note is that player's own
// private note about the friend, and is only filled in for the player's own list.
public sealed record FriendView(Guid PlayerId, string? Name, long Since, string? Note);

public sealed record BlockedPlayerView(Guid PlayerId, string Name, long BlockedAt);

internal static class FriendViews
{
    public static FriendRequestView ToView(this FriendRequest request) => new(
        request.Id,
        request.RequesterId,
        request.Requester.Name,
        request.ReceiverId,
        request.Receiver.Name,
        request.Message,
        StatusOf(request),
        UnixMs(request.CreatedAt),
        UnixMs(request.AcceptedAt),
        UnixMs(request.RejectedAt),
        UnixMs(request.CancelledAt));

    // withOwnerNote: true only when owner is the caller, so a note is never shown to anyone but its author.
    public static FriendView ToView(this Friend friend, Guid owner, bool withOwnerNote) => friend.PlayerId == owner
        ? new(friend.FriendId, friend.FriendPlayer.Name, UnixMs(friend.CreatedAt),
            withOwnerNote ? friend.PlayerNote : null)
        : new(friend.PlayerId, friend.Player.Name, UnixMs(friend.CreatedAt),
            withOwnerNote ? friend.FriendNote : null);

    public static BlockedPlayerView ToView(this BlacklistEntry entry) =>
        new(entry.BlockedPlayerId, entry.BlockedPlayer.Name, UnixMs(entry.CreatedAt));

    public static string StatusOf(FriendRequest request) =>
        request.AcceptedAt != null ? "accepted"
        : request.RejectedAt != null ? "rejected"
        : request.CancelledAt != null ? "cancelled"
        : "pending";
}
