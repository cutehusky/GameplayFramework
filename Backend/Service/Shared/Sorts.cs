namespace Service.Shared;

// Sort orders of the list APIs. The first value of each is the default; API values are the names, lower-case.

// GET /friends and /players/{id}/friends.
public enum FriendSort
{
    // By the friend's name.
    Name,
    // Most recently befriended first.
    Recent,
}

// GET /blocks.
public enum BlockSort
{
    // Most recently blocked first.
    Recent,
    // By the blocked player's name.
    Name,
}

// GET /friends/requests.
public enum FriendRequestSort
{
    Newest,
    Oldest,
}

// GET /groups/mine.
public enum MyGroupSort
{
    // In the order the player joined (first joined first).
    Joined,
    // Most recently joined first.
    Recent,
    // By group name.
    Name,
}

// GET /groups.
public enum GroupSearchSort
{
    // By group name.
    Name,
    // Most recently created first.
    Newest,
}

// GET /groups/{id}/members.
public enum MemberSort
{
    // Owner, then admins, then members; each by join time.
    Role,
    // By the member's name.
    Name,
    // First joined first.
    Joined,
}
