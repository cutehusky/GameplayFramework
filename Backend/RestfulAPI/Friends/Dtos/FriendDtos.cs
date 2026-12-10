using Service;
using Service.SocialModule.Services;

namespace RestfulAPI.Friends.Dtos;

// Request bodies and query parsing of the friend endpoints.

public record FriendRequestBody(Guid ReceiverId, string? Message);

// Empty or null clears the note.
public record FriendNoteBody(string? Note);

public record BlockBody(Guid PlayerId);

internal static class FriendQuery
{
    // "status" of GET /friends/requests; null or empty means pending. Throws 400 otherwise.
    public static FriendService.FriendRequestFilter ParseFilter(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? FriendService.FriendRequestFilter.Pending
            : Enum.TryParse<FriendService.FriendRequestFilter>(value, ignoreCase: true, out var filter)
              && Enum.IsDefined(filter)
                ? filter
                : throw new ServiceException(400, "status must be one of: all, pending, accepted, rejected, cancelled.");

    // "direction" of GET /friends/requests; null or empty means received. Throws 400 otherwise.
    public static FriendService.FriendRequestDirection ParseDirection(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? FriendService.FriendRequestDirection.Received
            : Enum.TryParse<FriendService.FriendRequestDirection>(value, ignoreCase: true, out var direction)
              && Enum.IsDefined(direction)
                ? direction
                : throw new ServiceException(400, "direction must be one of: received, sent.");
}
