using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Frameworks.Scripts.Core.Social
{
    // A group as returned by /groups. Timestamps are Unix milliseconds.
    public sealed class GroupInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string OwnerId { get; set; }
        public string OwnerName { get; set; }
        public int MemberCount { get; set; }
        public int MaxMembers { get; set; }
        public long CreatedAt { get; set; }
        // The caller's role (Owner, Admin, Member); set by ListMyGroupsAsync, and by
        // SearchGroupsAsync for groups the caller is in; null when the caller is not a member.
        public string MyRole { get; set; }
        // The group's chat room, created with the group.
        public string ChatRoomId { get; set; }
        // GroupVisibility.Public or Private.
        public string Visibility { get; set; }
        public bool IsPrivate => Visibility == GroupVisibility.Private;
    }

    // Private groups are left out of search and refuse join requests; players join them by invitation only.
    public static class GroupVisibility
    {
        public const string Public = "Public";
        public const string Private = "Private";
    }

    public sealed class GroupMemberInfo
    {
        public string PlayerId { get; set; }
        public string Name { get; set; }
        // Owner, Admin or Member.
        public string Role { get; set; }
        public long JoinedAt { get; set; }
    }

    public sealed class GroupInvitationInfo
    {
        public string Id { get; set; }
        public string GroupId { get; set; }
        public string GroupName { get; set; }
        public string InviterId { get; set; }
        public string InviterName { get; set; }
        public string InviteeId { get; set; }
        public string InviteeName { get; set; }
        // The role the invitee gets on accepting.
        public string Role { get; set; }
        public string Message { get; set; }
        // pending, accepted, rejected or cancelled.
        public string Status { get; set; }
        public long CreatedAt { get; set; }
    }

    public sealed class GroupJoinRequestInfo
    {
        public string Id { get; set; }
        public string GroupId { get; set; }
        public string GroupName { get; set; }
        public string RequesterId { get; set; }
        public string RequesterName { get; set; }
        public string Message { get; set; }
        public string Status { get; set; }
        public long CreatedAt { get; set; }
    }

    // Sort orders the backend accepts (?sort=); null means each list's default (the first listed).
    public static class GroupSorts
    {
        // Search: name, newest. My groups: joined (first joined first), recent (latest joined first), name.
        // Members: role (owner, admins, members), name, joined.
        public const string Name = "name";
        public const string Newest = "newest";
        public const string Joined = "joined";
        public const string Recent = "recent";
        public const string Role = "role";
    }

    public static class GroupRoleNames
    {
        public const string Owner = "Owner";
        public const string Admin = "Admin";
        public const string Member = "Member";

        // Mirrors the backend's default policy, to decide which buttons to show; the server still decides.
        public static bool CanManage(string role) => role is Owner or Admin;
    }

    // Client for the backend group API (REST /groups). Errors are RestApiException; use FriendApi.DescribeError.
    public static class GroupApi
    {
        public const int NameMinLength = 3;
        public const int NameMaxLength = 32;
        public const int DescriptionMaxLength = 500;
        public const int MessageMaxLength = 200;

        private static BackendApiClient Api =>
            AuthService.Instance.ApiClient ?? throw new InvalidOperationException("Sign in before using groups.");

        private static string Id(string id) => Uri.EscapeDataString(id);

        private static readonly R3.Subject<R3.Unit> ChangedSubject = new();

        // Fires after a page changed groups or memberships, so other open pages (the group list) can reload.
        public static R3.Observable<R3.Unit> Changed => ChangedSubject;

        public static void NotifyChanged() => ChangedSubject.OnNext(R3.Unit.Default);

        // ---- Groups ----

        // Returns the new group's ID; the caller becomes its owner.
        // visibility: GroupVisibility.Public or Private; null lets the server use Public.
        public static async UniTask<string> CreateGroupAsync(string name, string description,
            string visibility = null, CancellationToken cancellationToken = default)
        {
            var body = new JObject { ["name"] = name, ["description"] = description };
            if (visibility != null) body["visibility"] = visibility;
            return ReadId(await Api.PostJsonAsync<string>("/groups", body.ToString(Formatting.None),
                cancellationToken));
        }

        // Every list call returns one page: cursor is null for the first page, then the previous page's
        // NextCursor; limit 0 means the server default (20).

        // Matches public groups by name terms, fragments, or a group ID. An empty query lists public groups.
        // sort: GroupSorts.Name (default) or Newest.
        public static async UniTask<PageResult<GroupInfo>> SearchGroupsAsync(string query, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var parameters = string.IsNullOrWhiteSpace(query)
                ? null
                : new Dictionary<string, string> { ["q"] = query.Trim() };
            return await GetPageAsync<GroupInfo>("/groups", PageQuery.With(parameters, cursor, limit, sort),
                cancellationToken);
        }

        // The caller's groups (with MyRole). sort: GroupSorts.Joined (default), Recent or Name.
        public static UniTask<PageResult<GroupInfo>> ListMyGroupsAsync(string cursor = null, int limit = 0,
            string sort = null, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInfo>("/groups/mine", PageQuery.With(null, cursor, limit, sort), cancellationToken);

        // MyRole is the caller's role, null when not a member.
        public static async UniTask<GroupInfo> GetGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<GroupInfo>(
                await Api.GetAsync<string>($"/groups/{Id(groupId)}", cancellationToken: cancellationToken));

        // Null keeps the current value.
        // Null fields are left unchanged.
        public static UniTask UpdateGroupAsync(string groupId, string name, string description,
            string visibility = null, CancellationToken cancellationToken = default)
        {
            var body = new JObject();
            if (name != null) body["name"] = name;
            if (description != null) body["description"] = description;
            if (visibility != null) body["visibility"] = visibility;
            return Api.PatchJsonAsync<string>($"/groups/{Id(groupId)}", body.ToString(Formatting.None),
                cancellationToken);
        }

        public static UniTask DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/groups/{Id(groupId)}", cancellationToken: cancellationToken);

        // ---- Members ----

        // sort: GroupSorts.Role (owner, admins, members; each by join time; default), Name or Joined.
        public static UniTask<PageResult<GroupMemberInfo>> ListMembersAsync(string groupId, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupMemberInfo>($"/groups/{Id(groupId)}/members",
                PageQuery.With(null, cursor, limit, sort), cancellationToken);

        public static UniTask LeaveGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/leave", "{}", cancellationToken);

        public static UniTask RemoveMemberAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/groups/{Id(groupId)}/members/{Id(playerId)}",
                cancellationToken: cancellationToken);

        // role: Admin or Member.
        public static UniTask SetMemberRoleAsync(string groupId, string playerId, string role,
            CancellationToken cancellationToken = default) =>
            Api.PutJsonAsync<string>($"/groups/{Id(groupId)}/members/{Id(playerId)}/role",
                JsonConvert.SerializeObject(new { role }), cancellationToken);

        public static UniTask TransferOwnershipAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/transfer",
                JsonConvert.SerializeObject(new { playerId }), cancellationToken);

        // ---- Invitations ----

        // role: Admin or Member (only the owner can invite admins). Returns the invitation's ID.
        public static async UniTask<string> InviteAsync(string groupId, string inviteeId, string role,
            string message, CancellationToken cancellationToken = default) =>
            ReadId(await Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/invitations",
                JsonConvert.SerializeObject(new { inviteeId, role, message }), cancellationToken));

        // Pending invitations of a group (owner or admin), newest first.
        public static UniTask<PageResult<GroupInvitationInfo>> ListGroupInvitationsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInvitationInfo>($"/groups/{Id(groupId)}/invitations",
                PageQuery.With(null, cursor, limit), cancellationToken);

        // Pending invitations the caller received, newest first.
        public static UniTask<PageResult<GroupInvitationInfo>> ListMyInvitationsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInvitationInfo>("/groups/invitations", PageQuery.With(null, cursor, limit),
                cancellationToken);

        public static UniTask AcceptInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/accept", "{}", cancellationToken);

        public static UniTask RejectInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/reject", "{}", cancellationToken);

        public static UniTask CancelInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/cancel", "{}", cancellationToken);

        // ---- Join requests ----

        // Returns the join request's ID.
        public static async UniTask<string> RequestToJoinAsync(string groupId, string message,
            CancellationToken cancellationToken = default) =>
            ReadId(await Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/join-requests",
                JsonConvert.SerializeObject(new { message }), cancellationToken));

        // Pending join requests of a group (owner or admin), newest first.
        public static UniTask<PageResult<GroupJoinRequestInfo>> ListGroupJoinRequestsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupJoinRequestInfo>($"/groups/{Id(groupId)}/join-requests",
                PageQuery.With(null, cursor, limit), cancellationToken);

        // Pending join requests the caller sent, newest first.
        public static UniTask<PageResult<GroupJoinRequestInfo>> ListMyJoinRequestsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupJoinRequestInfo>("/groups/join-requests", PageQuery.With(null, cursor, limit),
                cancellationToken);

        public static UniTask AcceptJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/accept", "{}", cancellationToken);

        public static UniTask RejectJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/reject", "{}", cancellationToken);

        public static UniTask CancelJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/cancel", "{}", cancellationToken);

        private static string ReadId(string json) => (string)JObject.Parse(json)["id"];

        private static async UniTask<PageResult<T>> GetPageAsync<T>(string url, Dictionary<string, string> query,
            CancellationToken cancellationToken) =>
            PageResult<T>.Parse(await Api.GetAsync<string>(url, queryParams: query,
                cancellationToken: cancellationToken));
    }
}
