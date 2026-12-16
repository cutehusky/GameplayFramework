using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;

namespace Frameworks.Scripts.Core.Social
{
    public interface IGroupApi
    {
        UniTask<GroupRoles> GetRolesAsync(CancellationToken cancellationToken = default);

        UniTask<GroupActions> GetActionsAsync(CancellationToken cancellationToken = default);

        UniTask<string> CreateGroupAsync(string name, string description,
            string visibility = null, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupInfo>> SearchGroupsAsync(string query, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupInfo>> ListMyGroupsAsync(string cursor = null, int limit = 0,
            string sort = null, CancellationToken cancellationToken = default);

        UniTask<GroupInfo> GetGroupAsync(string groupId, CancellationToken cancellationToken = default);

        UniTask UpdateGroupAsync(string groupId, string name, string description,
            string visibility = null, CancellationToken cancellationToken = default);

        UniTask DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupMemberInfo>> ListMembersAsync(string groupId, string cursor = null,
            int limit = 0, string sort = null, CancellationToken cancellationToken = default);

        UniTask LeaveGroupAsync(string groupId, CancellationToken cancellationToken = default);

        UniTask RemoveMemberAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default);

        UniTask SetMemberRoleAsync(string groupId, string playerId, string role,
            CancellationToken cancellationToken = default);

        UniTask TransferOwnershipAsync(string groupId, string playerId,
            CancellationToken cancellationToken = default);

        UniTask<string> InviteAsync(string groupId, string inviteeId, string role,
            string message, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupInvitationInfo>> ListGroupInvitationsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupInvitationInfo>> ListMyInvitationsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default);

        UniTask AcceptInvitationAsync(string invitationId, CancellationToken cancellationToken = default);

        UniTask RejectInvitationAsync(string invitationId, CancellationToken cancellationToken = default);

        UniTask CancelInvitationAsync(string invitationId, CancellationToken cancellationToken = default);

        UniTask<string> RequestToJoinAsync(string groupId, string message,
            CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupJoinRequestInfo>> ListGroupJoinRequestsAsync(string groupId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default);

        UniTask<PageResult<GroupJoinRequestInfo>> ListMyJoinRequestsAsync(string cursor = null,
            int limit = 0, CancellationToken cancellationToken = default);

        UniTask AcceptJoinRequestAsync(string requestId, CancellationToken cancellationToken = default);

        UniTask RejectJoinRequestAsync(string requestId, CancellationToken cancellationToken = default);

        UniTask CancelJoinRequestAsync(string requestId, CancellationToken cancellationToken = default);
    }
}
