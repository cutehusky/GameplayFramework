# Friends, blocks and groups

Friendship is a mutual relationship. A block belongs to one player. Group membership gives a player a role and access to a shared chat room. These distinctions matter when deciding whether an action should revoke chat access.

| Change | Effect on chat |
| --- | --- |
| Accept a friend request | Satisfies a friends-only requirement for opening a new direct room. No room is created automatically. |
| Remove a friend | Leaves an existing direct room intact. |
| Block a player | Deactivates the direct room. Both players retain history. Shared group memberships remain intact. |
| Join a group | Grants access to its existing room, including older history. |
| Leave or get removed | Revokes access to that group room. |
| Delete a group | Soft-deletes the group and room together and revokes access for all members. |

## Friends and blocks

Start with [FriendEndpoints](../Backend/RestfulAPI/Friends/FriendEndpoints.cs), [FriendService](../Backend/Service/SocialModule/Services/FriendService.cs) and [DefaultFriendPolicy](../Backend/Service/SocialModule/Policies/DefaultFriendPolicy.cs).

1. Alice sends Bob a request with `POST /friends/requests`. The service checks the target's active status and preferences, blocks in either direction, existing friendship and pending requests in either direction. A crossed request returns 409. Bob can accept Alice's original request.
2. A request is pending while its accepted, rejected and cancelled timestamps are all null. Bob can accept or reject it. Alice can cancel it. Use the request ID from `GET /friends/requests` with `POST /friends/requests/{requestId}/{accept|reject|cancel}`. After a conflict, refresh the list before offering another action.
3. Acceptance checks the requester is still active and both players have capacity. It records acceptance and creates one friendship row with the requester and receiver. Queries consider both orientations. Removing the relationship uses `DELETE /friends/{friendId}` with the other player's ID.

The default `Friends:MaxSentActiveFriendRequests` is 10 and `Friends:MaxFriends` is 100. Sending checks the sender's limits. Acceptance rechecks both friend counts because a pending request reserves no space. Creation, acceptance and blocking lock the players in a database transaction. Direct-room creation uses the same lock namespace.

### Privacy and lookup cost

- `PUT /friends/{friendId}/note` updates only the caller's column. Whitespace clears the note. The other player has a separate column.
- `GET /players/{targetId}/friends` checks current visibility and bilateral block status. Use `GET /friends` for your own list. Friend lists support name or recent ordering. Requests use creation time and ID for stable pagination.
- [FriendMembershipCache](../Backend/Service/SocialModule/Services/FriendMembershipCache.cs) stores per-player ID snapshots for search and batch profile flags under `friend_service:player:<id>:friend` and `:blacklist`. The blocked flag combines both directions without identifying the blocker. The personal block list at `GET /blocks` shows outgoing blocks.
- Snapshots live for 60 seconds. A reader reserves the same key for 5 seconds and can publish only while its token matches. Deleting the key after a change also cancels an in-flight fill. Accept and remove invalidate both players' friend snapshots. Block clears both kinds for both players. Unblock clears blacklist snapshots. Permission checks use database rows.

### Direct-room edge cases

`POST /blocks` inserts a directional block, deletes the friendship and pending requests in both directions, and sets the direct room's `DeactivatedAt` in one transaction. History and reporting remain available. Sending, editing and deleting messages are disabled. Unblocking does not recreate a friendship or request.

**Reciprocal blocks need special care.** The current unblock path clears the room's `DeactivatedAt` without checking for a surviving reverse block. If both players block and only one unblocks, the room flag can disagree with the block table. Include this case in regression tests.

[ChatService](../Backend/Service/ChatModule/Services/ChatService.cs) checks blocks before returning an existing room from `POST /chat/rooms/direct`. It checks the target's friends-only preference only when creating a room. The smaller player ID goes first so a unique pair covers both directions. Use `GET /chat/rooms/direct/{targetId}` to look up history without opening a new conversation.

## Groups

See [GroupEndpoints](../Backend/RestfulAPI/Groups/GroupEndpoints.cs), [GroupService](../Backend/Service/SocialModule/Services/GroupService.cs) and [DefaultGroupPolicy](../Backend/Service/SocialModule/Policies/DefaultGroupPolicy.cs). Clients can retrieve role and action names from `/groups/roles` and `/groups/actions`. The service evaluates each operation against the caller's role.

| Default role | Actions |
| --- | --- |
| Member | Participate in chat and leave. |
| Admin | Also edit group details, invite members, manage pending invitations and join requests, and remove ordinary members. |
| Owner | Also invite or remove admins, change roles, transfer ownership and delete the group. Must transfer or delete before leaving. |

`POST /groups` creates the owner membership and group room together. Public is the default. Search at `GET /groups` excludes private groups even for an exact ID. Use `GET /groups/mine` for memberships. Making a group private stops new join requests while preserving pending ones.

### Two paths to membership

| Step | Invitation | Join request |
| --- | --- | --- |
| Start | Owner or admin posts to `/groups/{groupId}/invitations`. The target must be active, accept invitations and pass block checks. | Player posts to `/groups/{groupId}/join-requests` for a public group. |
| Review | Invitee lists `/groups/invitations`. Group managers can list outgoing invitations under the group. | Managers list `/groups/{groupId}/join-requests`. The requester tracks their own at `/groups/join-requests`. |
| Resolve | Invitee accepts or rejects. Inviter or authorized manager can cancel. | Owner or admin accepts or rejects. Requester can cancel. |
| Role on entry | Invited role | Member |

Post the decision to `/groups/invitations/{id}/{action}` or `/groups/join-requests/{id}/{action}`. Both paths converge on `AddMemberAsync`. It saves the accepted record before closing other pending invitations and requests for the same player and group. A stale acceptance that finds an existing member closes the pending record without adding a second membership.

### Transaction and publication order

1. For an existing group, take its transaction-scoped advisory lock and reread the relevant rows. A preliminary lookup by invitation or request ID only locates the group. Take a player lock after the group lock when checking the player's group count. Creation needs only the creator lock. Defaults are `Groups:MaxMembersPerGroup = 50` and `Groups:MaxGroupsPerPlayer = 5`, including owned groups.
2. For ownership transfer, demote the old owner to admin and save before promoting the new owner in the same transaction. The filtered unique index permits at most one owner per statement. The transaction keeps the intermediate state private.
3. On entry, initialize or reset the player's seen cursor to the room's current sequence before inserting the join notice. Join, leave, removal and deletion notices use the same room row lock as normal sends. This gives each notice a position in history even if delivery fails.
4. After commit, update room access and publish the notice independently of request cancellation. A deletion can carry its final notice on the membership change itself because former members lose the room subscription. See [chat delivery and recovery](chat-flow.md) for cache timing and reconnect behavior.

To exercise the boundary, race two acceptances for the final group slot, then remove the successful entrant with their chat open. Verify a single new membership and notice, an `unsubscribed` event on removal, and a 404 on a subsequent history read after revocation propagates. Rejoin and check the seen cursor starts at the pre-join room head.
