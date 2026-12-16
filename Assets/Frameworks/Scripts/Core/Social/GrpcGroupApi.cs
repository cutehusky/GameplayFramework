using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using System.Linq;
using Frameworks.Scripts.Core.Auth.Services;
using P = GrcpAPI.Groups.Dtos;

namespace Frameworks.Scripts.Core.Social
{
    internal sealed class GrpcGroupApi : IGroupApi
    {
        private readonly GrpcSession _session;
        private readonly P.Groups.GroupsClient _client;

        internal GrpcGroupApi(GrpcSession session)
        {
            _session = session;
            _client = new P.Groups.GroupsClient(session.Channel);
        }

        public async UniTask<GroupRoles> GetRolesAsync(CancellationToken cancellationToken = default)
        {
            var request = new P.GetRolesRequest();
            var reply = await _session.Call(options => _client.GetRolesAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<GroupActions> GetActionsAsync(CancellationToken cancellationToken = default)
        {
            var request = new P.GetActionsRequest();
            var reply = await _session.Call(options => _client.GetActionsAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<string> CreateGroupAsync(string name, string description,
            string visibility = null, CancellationToken cancellationToken = default)
        {
            var request = new P.CreateGroupRequest();
            request.Name = name ?? string.Empty;
            request.Description = description ?? string.Empty;
            if (visibility != null) request.Visibility = visibility;
            var reply = await _session.Call(options => _client.CreateGroupAsync(request, options), cancellationToken);
            return reply.GroupId;
        }

        public async UniTask<PageResult<GroupInfo>> SearchGroupsAsync(string query, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var request = new P.SearchGroupsRequest();
            request.Query = query?.Trim() ?? string.Empty;
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.SearchGroupsAsync(request, options), cancellationToken);
            return new PageResult<GroupInfo>
            {
                Items = reply.Groups.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask<PageResult<GroupInfo>> ListMyGroupsAsync(string cursor = null, int limit = 0,
            string sort = null, CancellationToken cancellationToken = default)
        {
            var request = new P.ListMyGroupsRequest();
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListMyGroupsAsync(request, options), cancellationToken);
            return new PageResult<GroupInfo>
            {
                Items = reply.Groups.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask<GroupInfo> GetGroupAsync(string groupId, CancellationToken cancellationToken = default)
        {
            var request = new P.GroupIdRequest();
            request.GroupId = groupId ?? string.Empty;
            var reply = await _session.Call(options => _client.GetGroupAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask UpdateGroupAsync(string groupId, string name, string description,
            string visibility = null, CancellationToken cancellationToken = default)
        {
            var request = new P.UpdateGroupRequest();
            request.GroupId = groupId ?? string.Empty;
            if (name != null) request.Name = name;
            if (description != null) request.Description = description;
            if (visibility != null) request.Visibility = visibility;
            await _session.Call(options => _client.UpdateGroupAsync(request, options), cancellationToken);
        }

        public async UniTask DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default)
        {
            var request = new P.GroupIdRequest();
            request.GroupId = groupId ?? string.Empty;
            await _session.Call(options => _client.DeleteGroupAsync(request, options), cancellationToken);
        }

        public async UniTask<PageResult<GroupMemberInfo>> ListMembersAsync(string groupId, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default)
        {
            var request = new P.ListMembersRequest();
            request.GroupId = groupId ?? string.Empty;
            request.Sort = sort ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListMembersAsync(request, options), cancellationToken);
            return new PageResult<GroupMemberInfo>
            {
                Items = reply.Members.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask LeaveGroupAsync(string groupId, CancellationToken cancellationToken = default)
        {
            var request = new P.GroupIdRequest();
            request.GroupId = groupId ?? string.Empty;
            await _session.Call(options => _client.LeaveGroupAsync(request, options), cancellationToken);
        }

        public async UniTask RemoveMemberAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.MemberRequest();
            request.GroupId = groupId ?? string.Empty;
            request.PlayerId = playerId ?? string.Empty;
            await _session.Call(options => _client.RemoveMemberAsync(request, options), cancellationToken);
        }

        public async UniTask SetMemberRoleAsync(string groupId, string playerId, string role,
            CancellationToken cancellationToken = default)
        {
            var request = new P.SetMemberRoleRequest();
            request.GroupId = groupId ?? string.Empty;
            request.PlayerId = playerId ?? string.Empty;
            request.Role = role ?? string.Empty;
            await _session.Call(options => _client.SetMemberRoleAsync(request, options), cancellationToken);
        }

        public async UniTask TransferOwnershipAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.MemberRequest();
            request.GroupId = groupId ?? string.Empty;
            request.PlayerId = playerId ?? string.Empty;
            await _session.Call(options => _client.TransferOwnershipAsync(request, options), cancellationToken);
        }

        public async UniTask<string> InviteAsync(string groupId, string inviteeId, string role,
            string message, CancellationToken cancellationToken = default)
        {
            var request = new P.InviteRequest();
            request.GroupId = groupId ?? string.Empty;
            request.InviteeId = inviteeId ?? string.Empty;
            if (role != null) request.Role = role;
            if (message != null) request.Message = message;
            var reply = await _session.Call(options => _client.InviteAsync(request, options), cancellationToken);
            return reply.InvitationId;
        }

        public async UniTask<PageResult<GroupInvitationInfo>> ListGroupInvitationsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default)
        {
            var request = new P.ListGroupInvitationsRequest();
            request.GroupId = groupId ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListGroupInvitationsAsync(request, options), cancellationToken);
            return new PageResult<GroupInvitationInfo>
            {
                Items = reply.Invitations.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask<PageResult<GroupInvitationInfo>> ListMyInvitationsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default)
        {
            var request = new P.ListMyInvitationsRequest();
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListMyInvitationsAsync(request, options), cancellationToken);
            return new PageResult<GroupInvitationInfo>
            {
                Items = reply.Invitations.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask AcceptInvitationAsync(string invitationId, CancellationToken cancellationToken = default)
        {
            var request = new P.InvitationIdRequest();
            request.InvitationId = invitationId ?? string.Empty;
            await _session.Call(options => _client.AcceptInvitationAsync(request, options), cancellationToken);
        }

        public async UniTask RejectInvitationAsync(string invitationId, CancellationToken cancellationToken = default)
        {
            var request = new P.InvitationIdRequest();
            request.InvitationId = invitationId ?? string.Empty;
            await _session.Call(options => _client.RejectInvitationAsync(request, options), cancellationToken);
        }

        public async UniTask CancelInvitationAsync(string invitationId, CancellationToken cancellationToken = default)
        {
            var request = new P.InvitationIdRequest();
            request.InvitationId = invitationId ?? string.Empty;
            await _session.Call(options => _client.CancelInvitationAsync(request, options), cancellationToken);
        }

        public async UniTask<string> RequestToJoinAsync(string groupId, string message,
            CancellationToken cancellationToken = default)
        {
            var request = new P.JoinRequestRequest();
            request.GroupId = groupId ?? string.Empty;
            if (message != null) request.Message = message;
            var reply = await _session.Call(options => _client.RequestToJoinAsync(request, options), cancellationToken);
            return reply.RequestId;
        }

        public async UniTask<PageResult<GroupJoinRequestInfo>> ListGroupJoinRequestsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default)
        {
            var request = new P.ListGroupJoinRequestsRequest();
            request.GroupId = groupId ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListGroupJoinRequestsAsync(request, options), cancellationToken);
            return new PageResult<GroupJoinRequestInfo>
            {
                Items = reply.Requests.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask<PageResult<GroupJoinRequestInfo>> ListMyJoinRequestsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default)
        {
            var request = new P.ListMyJoinRequestsRequest();
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListMyJoinRequestsAsync(request, options), cancellationToken);
            return new PageResult<GroupJoinRequestInfo>
            {
                Items = reply.Requests.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
        }

        public async UniTask AcceptJoinRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.JoinRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.AcceptJoinRequestAsync(request, options), cancellationToken);
        }

        public async UniTask RejectJoinRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.JoinRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.RejectJoinRequestAsync(request, options), cancellationToken);
        }

        public async UniTask CancelJoinRequestAsync(string requestId, CancellationToken cancellationToken = default)
        {
            var request = new P.JoinRequestIdRequest();
            request.RequestId = requestId ?? string.Empty;
            await _session.Call(options => _client.CancelJoinRequestAsync(request, options), cancellationToken);
        }

        private static GroupRoles Map(P.RolesReply value) => new GroupRoles
        {
            Roles = value.Roles.ToArray(),
            OwnerRole = value.OwnerRole,
            AdminRole = value.AdminRole,
            MemberRole = value.MemberRole
        };

        private static GroupActions Map(P.ActionsReply value) => new GroupActions
        {
            Actions = value.Actions.ToArray()
        };

        private static GroupInfo Map(P.GroupInfo value) => new GroupInfo
        {
            Id = value.Id,
            Name = value.Name,
            Description = value.Description,
            OwnerId = value.OwnerId,
            OwnerName = value.OwnerName,
            MemberCount = value.MemberCount,
            MaxMembers = value.MaxMembers,
            CreatedAt = value.CreatedAt,
            MyRole = value.HasMyRole ? value.MyRole : null,
            ChatRoomId = value.ChatRoomId,
            Visibility = value.Visibility
        };

        private static GroupMemberInfo Map(P.MemberInfo value) => new GroupMemberInfo
        {
            PlayerId = value.PlayerId,
            Name = value.Name,
            Role = value.Role,
            JoinedAt = value.JoinedAt
        };

        private static GroupInvitationInfo Map(P.InvitationInfo value) => new GroupInvitationInfo
        {
            Id = value.Id,
            GroupId = value.GroupId,
            GroupName = value.GroupName,
            InviterId = value.InviterId,
            InviterName = value.InviterName,
            InviteeId = value.InviteeId,
            InviteeName = value.InviteeName,
            Role = value.Role,
            Message = value.Message,
            Status = value.Status,
            CreatedAt = value.CreatedAt
        };

        private static GroupJoinRequestInfo Map(P.JoinRequestInfo value) => new GroupJoinRequestInfo
        {
            Id = value.Id,
            GroupId = value.GroupId,
            GroupName = value.GroupName,
            RequesterId = value.RequesterId,
            RequesterName = value.RequesterName,
            Message = value.Message,
            Status = value.Status,
            CreatedAt = value.CreatedAt
        };
    }
}
