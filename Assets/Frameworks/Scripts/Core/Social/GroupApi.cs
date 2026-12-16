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
    public sealed class GroupRoles
    {
        public string[] Roles { get; set; }
        public string OwnerRole { get; set; }
        public string AdminRole { get; set; }
        public string MemberRole { get; set; }
    }

    public sealed class GroupActions
    {
        public string[] Actions { get; set; }
    }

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

    // Client for the backend group API. Errors are RestApiException; use FriendApi.DescribeError.
    public static class GroupApi
    {
        public const int NameMinLength = 3;
        public const int NameMaxLength = 32;
        public const int DescriptionMaxLength = 500;
        public const int MessageMaxLength = 200;

        public static IGroupApi Service => AuthService.Instance.ApiClient?.Groups
            ?? throw new InvalidOperationException("Sign in before using groups.");

        private static readonly R3.Subject<R3.Unit> ChangedSubject = new();

        // Fires after a page changed groups or memberships, so other open pages (the group list) can reload.
        public static R3.Observable<R3.Unit> Changed => ChangedSubject;

        public static void NotifyChanged() => ChangedSubject.OnNext(R3.Unit.Default);

        public static UniTask<GroupRoles> GetRolesAsync(CancellationToken cancellationToken = default) =>
            Service.GetRolesAsync(cancellationToken);

        public static UniTask<GroupActions> GetActionsAsync(CancellationToken cancellationToken = default) =>
            Service.GetActionsAsync(cancellationToken);

        public static UniTask<string> CreateGroupAsync(string name, string description,
            string visibility = null, CancellationToken cancellationToken = default) =>
            Service.CreateGroupAsync(name, description, visibility, cancellationToken);

        public static UniTask<PageResult<GroupInfo>> SearchGroupsAsync(string query, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            Service.SearchGroupsAsync(query, cursor, limit, sort, cancellationToken);

        public static UniTask<PageResult<GroupInfo>> ListMyGroupsAsync(string cursor = null, int limit = 0,
            string sort = null, CancellationToken cancellationToken = default) =>
            Service.ListMyGroupsAsync(cursor, limit, sort, cancellationToken);

        public static UniTask<GroupInfo> GetGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Service.GetGroupAsync(groupId, cancellationToken);

        public static UniTask UpdateGroupAsync(string groupId, string name, string description,
            string visibility = null, CancellationToken cancellationToken = default) =>
            Service.UpdateGroupAsync(groupId, name, description, visibility, cancellationToken);

        public static UniTask DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Service.DeleteGroupAsync(groupId, cancellationToken);

        public static UniTask<PageResult<GroupMemberInfo>> ListMembersAsync(string groupId, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default) =>
            Service.ListMembersAsync(groupId, cursor, limit, sort, cancellationToken);

        public static UniTask LeaveGroupAsync(string groupId, CancellationToken cancellationToken = default) =>
            Service.LeaveGroupAsync(groupId, cancellationToken);

        public static UniTask RemoveMemberAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Service.RemoveMemberAsync(groupId, playerId, cancellationToken);

        public static UniTask SetMemberRoleAsync(string groupId, string playerId, string role,
            CancellationToken cancellationToken = default) =>
            Service.SetMemberRoleAsync(groupId, playerId, role, cancellationToken);

        public static UniTask TransferOwnershipAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default) =>
            Service.TransferOwnershipAsync(groupId, playerId, cancellationToken);

        public static UniTask<string> InviteAsync(string groupId, string inviteeId, string role,
            string message, CancellationToken cancellationToken = default) =>
            Service.InviteAsync(groupId, inviteeId, role, message, cancellationToken);

        public static UniTask<PageResult<GroupInvitationInfo>> ListGroupInvitationsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            Service.ListGroupInvitationsAsync(groupId, cursor, limit, cancellationToken);

        public static UniTask<PageResult<GroupInvitationInfo>> ListMyInvitationsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            Service.ListMyInvitationsAsync(cursor, limit, cancellationToken);

        public static UniTask AcceptInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Service.AcceptInvitationAsync(invitationId, cancellationToken);

        public static UniTask RejectInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Service.RejectInvitationAsync(invitationId, cancellationToken);

        public static UniTask CancelInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
            Service.CancelInvitationAsync(invitationId, cancellationToken);

        public static UniTask<string> RequestToJoinAsync(string groupId, string message,
            CancellationToken cancellationToken = default) =>
            Service.RequestToJoinAsync(groupId, message, cancellationToken);

        public static UniTask<PageResult<GroupJoinRequestInfo>> ListGroupJoinRequestsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default) =>
            Service.ListGroupJoinRequestsAsync(groupId, cursor, limit, cancellationToken);

        public static UniTask<PageResult<GroupJoinRequestInfo>> ListMyJoinRequestsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default) =>
            Service.ListMyJoinRequestsAsync(cursor, limit, cancellationToken);

        public static UniTask AcceptJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.AcceptJoinRequestAsync(requestId, cancellationToken);

        public static UniTask RejectJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.RejectJoinRequestAsync(requestId, cancellationToken);

        public static UniTask CancelJoinRequestAsync(string requestId, CancellationToken cancellationToken = default) =>
            Service.CancelJoinRequestAsync(requestId, cancellationToken);
    }
}
