namespace RestfulAPI.Groups.Dtos;

// Request bodies of the group endpoints.

// Visibility: Public (default) or Private, exact case. Private groups are left out of search and refuse join requests.
public record CreateGroupBody(string Name, string? Description, string? Visibility);

// Null fields are left unchanged.
public record UpdateGroupBody(string? Name, string? Description, string? Visibility);

// Admin or Member.
public record RoleBody(string Role);

public record TransferBody(Guid PlayerId);

// Role: Admin or Member (default Member; only the owner can invite admins).
public record InviteBody(Guid InviteeId, string? Role, string? Message);

public record JoinBody(string? Message);
