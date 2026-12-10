using GrcpAPI.Friends.Dtos;
using Service.SocialModule.Models;
using static GrcpAPI.Timestamps;

namespace GrcpAPI.Friends.Views;

// Maps friend models to the reply messages of friends.proto (Dtos/friends.proto).
internal static class FriendViews
{
    public static FriendRequestInfo ToInfo(this FriendRequest request)
    {
        var info = new FriendRequestInfo
        {
            Id = request.Id.ToString("D"),
            RequesterId = request.RequesterId.ToString("D"),
            RequesterName = request.Requester.Name,
            ReceiverId = request.ReceiverId.ToString("D"),
            ReceiverName = request.Receiver.Name,
            Status = StatusOf(request),
            CreatedAt = UnixMs(request.CreatedAt)
        };
        if (request.Message is { } message) info.Message = message;
        if (request.AcceptedAt is { } acceptedAt) info.AcceptedAt = UnixMs(acceptedAt);
        if (request.RejectedAt is { } rejectedAt) info.RejectedAt = UnixMs(rejectedAt);
        if (request.CancelledAt is { } cancelledAt) info.CancelledAt = UnixMs(cancelledAt);
        return info;
    }

    // The friendship seen from owner. withOwnerNote: true only for the caller's own list, so a note is never
    // shown to anyone but its author.
    public static FriendInfo ToInfo(this Friend friend, Guid owner, bool withOwnerNote)
    {
        var ownerIsPlayer = friend.PlayerId == owner;
        var info = new FriendInfo
        {
            PlayerId = (ownerIsPlayer ? friend.FriendId : friend.PlayerId).ToString("D"),
            Name = (ownerIsPlayer ? friend.FriendPlayer : friend.Player).Name,
            Since = UnixMs(friend.CreatedAt)
        };
        var note = ownerIsPlayer ? friend.PlayerNote : friend.FriendNote;
        if (withOwnerNote && note is not null) info.Note = note;
        return info;
    }

    public static BlockedPlayerInfo ToInfo(this BlacklistEntry entry) => new()
    {
        PlayerId = entry.BlockedPlayerId.ToString("D"),
        Name = entry.BlockedPlayer.Name,
        BlockedAt = UnixMs(entry.CreatedAt)
    };

    private static string StatusOf(FriendRequest request) =>
        request.AcceptedAt != null ? "accepted"
        : request.RejectedAt != null ? "rejected"
        : request.CancelledAt != null ? "cancelled"
        : "pending";
}
