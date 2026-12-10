using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    public enum GroupDetailTab
    {
        Members,
        Invitations,
        JoinRequests
    }

    // One group: its members, and for the owner/admins editing, inviting and handling join requests.
    // Buttons follow the backend's default rules (GroupRoleNames); the server enforces the real policy.
    public class GroupDetailPageViewModel : SocialPageViewModel
    {
        private readonly ReactiveProperty<GroupInfo> _group = new(null);
        private readonly ReactiveProperty<string> _myRole = new(null);
        private readonly ReactiveProperty<GroupDetailTab> _tab = new(GroupDetailTab.Members);
        private readonly ReactiveProperty<IReadOnlyList<GroupMemberInfo>> _members =
            new(Array.Empty<GroupMemberInfo>());
        private readonly ReactiveProperty<IReadOnlyList<GroupInvitationInfo>> _invitations =
            new(Array.Empty<GroupInvitationInfo>());
        private readonly ReactiveProperty<IReadOnlyList<GroupJoinRequestInfo>> _joinRequests =
            new(Array.Empty<GroupJoinRequestInfo>());
        private readonly ReactiveProperty<bool> _isEditOpen = new(false);
        private string _groupId;
        private string _myPlayerId;

        public ReadOnlyReactiveProperty<GroupInfo> Group => _group;
        // Owner, Admin, Member, or null when the player is not a member.
        public ReadOnlyReactiveProperty<string> MyRole => _myRole;
        public ReadOnlyReactiveProperty<GroupDetailTab> Tab => _tab;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupMemberInfo>> Members => _members;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupInvitationInfo>> Invitations => _invitations;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupJoinRequestInfo>> JoinRequests => _joinRequests;
        public ReadOnlyReactiveProperty<bool> IsEditOpen => _isEditOpen;

        public ReactiveProperty<string> EditName { get; } = new(string.Empty);
        public ReactiveProperty<string> EditDescription { get; } = new(string.Empty);
        public ReactiveProperty<string> InviteeId { get; } = new(string.Empty);
        public ReactiveProperty<string> InviteMessage { get; } = new(string.Empty);

        public string MyPlayerId => _myPlayerId;
        public bool IsOwner => _myRole.Value == GroupRoleNames.Owner;
        public bool CanManage => GroupRoleNames.CanManage(_myRole.Value);

        public GroupDetailPageViewModel()
        {
            Disposables.Add(_group);
            Disposables.Add(_myRole);
            Disposables.Add(_tab);
            Disposables.Add(_members);
            Disposables.Add(_invitations);
            Disposables.Add(_joinRequests);
            Disposables.Add(_isEditOpen);
            Disposables.Add(EditName);
            Disposables.Add(EditDescription);
            Disposables.Add(InviteeId);
            Disposables.Add(InviteMessage);
        }

        // Called right after the page is shown (UIManager.ShowPage<GroupDetailPage>().Open(id)).
        public void Open(string groupId)
        {
            _groupId = groupId;
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            if (_groupId == null)
                return;
            await RunAsync(async token =>
            {
                _myPlayerId ??= (await AuthService.Instance.GetPlayerSessionAsync(cancellationToken: token))?.PlayerId;
                var group = await GroupApi.GetGroupAsync(_groupId, token);
                var members = await GroupApi.ListMembersAsync(_groupId, token);
                _group.Value = group;
                _members.Value = members;
                _myRole.Value = members.Find(m => m.PlayerId == _myPlayerId)?.Role;

                if (!CanManage && _tab.Value != GroupDetailTab.Members)
                    _tab.Value = GroupDetailTab.Members;
                await LoadTabAsync(token);
            });
        }

        public void ShowTab(GroupDetailTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab || (tab != GroupDetailTab.Members && !CanManage))
                return;
            _tab.Value = tab;
            SetStatus(string.Empty);
            RunAsync(LoadTabAsync).Forget();
        }

        private async UniTask LoadTabAsync(System.Threading.CancellationToken token)
        {
            switch (_tab.Value)
            {
                case GroupDetailTab.Invitations:
                    _invitations.Value = await GroupApi.ListGroupInvitationsAsync(_groupId, token);
                    break;
                case GroupDetailTab.JoinRequests:
                    _joinRequests.Value = await GroupApi.ListGroupJoinRequestsAsync(_groupId, token);
                    break;
            }
        }

        // ---- Group ----

        public void ToggleEdit()
        {
            if (!_isEditOpen.Value && _group.Value is { } group)
            {
                EditName.Value = group.Name;
                EditDescription.Value = group.Description;
            }
            _isEditOpen.Value = !_isEditOpen.Value;
        }

        public async UniTask SaveEditAsync()
        {
            var group = _group.Value;
            if (group == null)
                return;
            var name = EditName.Value?.Trim() ?? string.Empty;
            var description = EditDescription.Value?.Trim() ?? string.Empty;
            if (name.Length < GroupApi.NameMinLength || name.Length > GroupApi.NameMaxLength)
            {
                SetStatus($"The group name must be {GroupApi.NameMinLength}-{GroupApi.NameMaxLength} characters.");
                return;
            }

            if (await RunAsync(token => GroupApi.UpdateGroupAsync(_groupId,
                    name == group.Name ? null : name,
                    description == group.Description ? null : description, token), "Group updated."))
            {
                _isEditOpen.Value = false;
                await AfterChangeAsync();
            }
        }

        public async UniTask DeleteAsync()
        {
            if (await RunAsync(token => GroupApi.DeleteGroupAsync(_groupId, token)))
                CloseAfterChange();
        }

        public async UniTask LeaveAsync()
        {
            if (await RunAsync(token => GroupApi.LeaveGroupAsync(_groupId, token)))
                CloseAfterChange();
        }

        // For a player who is not a member yet.
        public async UniTask RequestToJoinAsync()
        {
            var message = InviteMessage.Value?.Trim();
            if (await RunAsync(token => GroupApi.RequestToJoinAsync(_groupId, message, token),
                    "Join request sent. An owner or admin will answer."))
                InviteMessage.Value = string.Empty;
        }

        // ---- Members ----

        public bool CanRemove(GroupMemberInfo member) =>
            member.PlayerId != _myPlayerId && member.Role != GroupRoleNames.Owner &&
            (IsOwner || (CanManage && member.Role == GroupRoleNames.Member));

        public bool CanChangeRole(GroupMemberInfo member) => IsOwner && member.Role != GroupRoleNames.Owner;

        public async UniTask RemoveAsync(GroupMemberInfo member)
        {
            if (await RunAsync(token => GroupApi.RemoveMemberAsync(_groupId, member.PlayerId, token),
                    $"Removed {member.Name}."))
                await AfterChangeAsync();
        }

        // Admin <-> Member.
        public async UniTask ToggleAdminAsync(GroupMemberInfo member)
        {
            var role = member.Role == GroupRoleNames.Admin ? GroupRoleNames.Member : GroupRoleNames.Admin;
            if (await RunAsync(token => GroupApi.SetMemberRoleAsync(_groupId, member.PlayerId, role, token),
                    $"{member.Name} is now {(role == GroupRoleNames.Admin ? "an admin" : "a member")}."))
                await AfterChangeAsync();
        }

        public async UniTask TransferOwnershipAsync(GroupMemberInfo member)
        {
            if (await RunAsync(token => GroupApi.TransferOwnershipAsync(_groupId, member.PlayerId, token),
                    $"{member.Name} now owns the group. You are an admin."))
                await AfterChangeAsync();
        }

        // ---- Invitations ----

        public async UniTask InviteAsync(bool asAdmin)
        {
            var id = InviteeId.Value?.Trim() ?? string.Empty;
            if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty)
            {
                SetStatus("Enter the player ID of the person you want to invite.");
                return;
            }

            var message = InviteMessage.Value?.Trim();
            if (await RunAsync(token => GroupApi.InviteAsync(_groupId, guid.ToString("D"),
                    asAdmin ? GroupRoleNames.Admin : GroupRoleNames.Member, message, token), "Invitation sent."))
            {
                InviteeId.Value = string.Empty;
                InviteMessage.Value = string.Empty;
                if (_tab.Value == GroupDetailTab.Invitations)
                    await RunAsync(LoadTabAsync);
            }
        }

        public async UniTask CancelInvitationAsync(GroupInvitationInfo invitation)
        {
            if (await RunAsync(token => GroupApi.CancelInvitationAsync(invitation.Id, token),
                    $"Withdrew the invitation to {invitation.InviteeName}."))
                _invitations.Value = Without(_invitations.Value, item => item.Id == invitation.Id);
        }

        // ---- Join requests ----

        public async UniTask AcceptJoinRequestAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.AcceptJoinRequestAsync(request.Id, token),
                    $"{request.RequesterName} joined the group."))
            {
                _joinRequests.Value = Without(_joinRequests.Value, item => item.Id == request.Id);
                await AfterChangeAsync();
            }
        }

        public async UniTask RejectJoinRequestAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.RejectJoinRequestAsync(request.Id, token),
                    $"Rejected {request.RequesterName}."))
                _joinRequests.Value = Without(_joinRequests.Value, item => item.Id == request.Id);
        }

        // ---- Helpers ----

        // Reloads this page and tells other pages (the group list) to reload, keeping the status message.
        private async UniTask AfterChangeAsync()
        {
            var status = Status.CurrentValue;
            GroupApi.NotifyChanged();
            await RefreshAsync();
            if (string.IsNullOrEmpty(Status.CurrentValue))
                SetStatus(status);
        }

        private void CloseAfterChange()
        {
            GroupApi.NotifyChanged();
            Back();
        }

        private static IReadOnlyList<T> Without<T>(IReadOnlyList<T> items, Predicate<T> match)
        {
            var list = new List<T>(items);
            list.RemoveAll(match);
            return list;
        }
    }
}
