using Service;
using Service.SocialModule.Services;

namespace GrcpAPI.Friends.Dtos;

// Parses the string fields of ListFriendRequestsRequest (friends.proto); INVALID_ARGUMENT otherwise.
internal static class FriendQuery
{
    // Empty means pending.
    public static FriendService.FriendRequestFilter ParseFilter(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? FriendService.FriendRequestFilter.Pending
            : Enum.TryParse<FriendService.FriendRequestFilter>(value, ignoreCase: true, out var filter)
              && Enum.IsDefined(filter)
                ? filter
                : throw new ServiceException(400, "status must be one of: all, pending, accepted, rejected, cancelled.");

    // Empty means received.
    public static FriendService.FriendRequestDirection ParseDirection(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? FriendService.FriendRequestDirection.Received
            : Enum.TryParse<FriendService.FriendRequestDirection>(value, ignoreCase: true, out var direction)
              && Enum.IsDefined(direction)
                ? direction
                : throw new ServiceException(400, "direction must be one of: received, sent.");
}
