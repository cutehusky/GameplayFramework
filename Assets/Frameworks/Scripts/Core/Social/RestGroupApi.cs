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
    internal sealed class RestGroupApi : IGroupApi
    {
        private readonly BackendApiClient Api;

        internal RestGroupApi(BackendApiClient api) => Api = api;

        private static string Id(string id) => Uri.EscapeDataString(id);

        public async UniTask<GroupRoles> GetRolesAsync(CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<GroupRoles>(await Api.GetAsync<string>("/groups/roles", cancellationToken: cancellationToken));

        public async UniTask<GroupActions> GetActionsAsync(CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<GroupActions>(await Api.GetAsync<string>("/groups/actions", cancellationToken: cancellationToken));

        // ---- Groups ----

        // Returns the new group's ID; the caller becomes its owner.
        // visibility: GroupVisibility.Public or Private; null lets the server use Public.
        public async UniTask<string> CreateGroupAsync(string name, string description,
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
        public async UniTask<PageResult<GroupInfo>> SearchGroupsAsync(string query, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var parameters = string.IsNullOrWhiteSpace(query)
                ? null
                : new Dictionary<string, string> { ["q"] = query.Trim() };
            return await GetPageAsync<GroupInfo>("/groups", PageQuery.With(parameters, cursor, limit, sort),
                cancellationToken);
        }

        // The caller's groups (with MyRole). sort: GroupSorts.Joined (default), Recent or Name.
        public UniTask<PageResult<GroupInfo>> ListMyGroupsAsync(string cursor = null, int limit = 0,
            string sort = null, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInfo>("/groups/mine", PageQuery.With(null, cursor, limit, sort), cancellationToken);

        // MyRole is the caller's role, null when not a member.
        public async UniTask<GroupInfo> GetGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            JsonConvert.DeserializeObject<GroupInfo>(
                await Api.GetAsync<string>($"/groups/{Id(groupId)}", cancellationToken: cancellationToken));

        // Null keeps the current value.
        // Null fields are left unchanged.
        public UniTask UpdateGroupAsync(string groupId, string name, string description,
            string visibility = null, CancellationToken cancellationToken = default)
        {
            var body = new JObject();
            if (name != null) body["name"] = name;
            if (description != null) body["description"] = description;
            if (visibility != null) body["visibility"] = visibility;
            return Api.PatchJsonAsync<string>($"/groups/{Id(groupId)}", body.ToString(Formatting.None),
                cancellationToken);
        }

        public UniTask DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/groups/{Id(groupId)}", cancellationToken: cancellationToken);

        // ---- Members ----

        // sort: GroupSorts.Role (owner, admins, members; each by join time; default), Name or Joined.
        public UniTask<PageResult<GroupMemberInfo>> ListMembersAsync(string groupId, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupMemberInfo>($"/groups/{Id(groupId)}/members",
                PageQuery.With(null, cursor, limit, sort), cancellationToken);

        public UniTask LeaveGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/leave", "{}", cancellationToken);

        public UniTask RemoveMemberAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Api.DeleteAsync<string>($"/groups/{Id(groupId)}/members/{Id(playerId)}",
                cancellationToken: cancellationToken);

        // role: Admin or Member.
        public UniTask SetMemberRoleAsync(string groupId, string playerId, string role,
            CancellationToken cancellationToken = default) =>
            Api.PutJsonAsync<string>($"/groups/{Id(groupId)}/members/{Id(playerId)}/role",
                JsonConvert.SerializeObject(new { role }), cancellationToken);

        public UniTask TransferOwnershipAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/transfer",
                JsonConvert.SerializeObject(new { playerId }), cancellationToken);

        // ---- Invitations ----

        // role: Admin or Member (only the owner can invite admins). Returns the invitation's ID.
        public async UniTask<string> InviteAsync(string groupId, string inviteeId, string role,
            string message, CancellationToken cancellationToken = default) =>
            ReadId(await Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/invitations",
                JsonConvert.SerializeObject(new { inviteeId, role, message }), cancellationToken));

        // Pending invitations of a group (owner or admin), newest first.
        public UniTask<PageResult<GroupInvitationInfo>> ListGroupInvitationsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInvitationInfo>($"/groups/{Id(groupId)}/invitations",
                PageQuery.With(null, cursor, limit), cancellationToken);

        // Pending invitations the caller received, newest first.
        public UniTask<PageResult<GroupInvitationInfo>> ListMyInvitationsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupInvitationInfo>("/groups/invitations", PageQuery.With(null, cursor, limit),
                cancellationToken);

        public UniTask AcceptInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/accept", "{}", cancellationToken);

        public UniTask RejectInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/reject", "{}", cancellationToken);

        public UniTask CancelInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/invitations/{Id(invitationId)}/cancel", "{}", cancellationToken);

        // ---- Join requests ----

        // Returns the join request's ID.
        public async UniTask<string> RequestToJoinAsync(string groupId, string message,
            CancellationToken cancellationToken = default) =>
            ReadId(await Api.PostJsonAsync<string>($"/groups/{Id(groupId)}/join-requests",
                JsonConvert.SerializeObject(new { message }), cancellationToken));

        // Pending join requests of a group (owner or admin), newest first.
        public UniTask<PageResult<GroupJoinRequestInfo>> ListGroupJoinRequestsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupJoinRequestInfo>($"/groups/{Id(groupId)}/join-requests",
                PageQuery.With(null, cursor, limit), cancellationToken);

        // Pending join requests the caller sent, newest first.
        public UniTask<PageResult<GroupJoinRequestInfo>> ListMyJoinRequestsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            GetPageAsync<GroupJoinRequestInfo>("/groups/join-requests", PageQuery.With(null, cursor, limit),
                cancellationToken);

        public UniTask AcceptJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/accept", "{}", cancellationToken);

        public UniTask RejectJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/reject", "{}", cancellationToken);

        public UniTask CancelJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Api.PostJsonAsync<string>($"/groups/join-requests/{Id(requestId)}/cancel", "{}", cancellationToken);

        private static string ReadId(string json) => (string)JObject.Parse(json)["id"];

        private async UniTask<PageResult<T>> GetPageAsync<T>(string url, Dictionary<string, string> query,
            CancellationToken cancellationToken) =>
            PageResult<T>.Parse(await Api.GetAsync<string>(url, queryParams: query,
                cancellationToken: cancellationToken));
    }
}
