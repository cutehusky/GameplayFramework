namespace RestfulAPI.Groups.Dtos;

// Request bodies of the group endpoints.

public record CreateGroupBody(string Name, string? Description);

// Null fields are left unchanged.
public record UpdateGroupBody(string? Name, string? Description);

// Admin or Member.
public record RoleBody(string Role);

public record TransferBody(Guid PlayerId);

// Role: Admin or Member (default Member; only the owner can invite admins).
public record InviteBody(Guid InviteeId, string? Role, string? Message);

public record JoinBody(string? Message);
