using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.UI;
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
    public class GroupDetailPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<GroupInfo> _group = new(null);
        private readonly ReactiveProperty<string> _myRole = new(null);
        private readonly ReactiveProperty<GroupDetailTab> _tab = new(GroupDetailTab.Members);
        private readonly PagedList<GroupMemberInfo> _members;
        private readonly SortChoice _memberSort =
            new((GroupSorts.Role, "Role"), (GroupSorts.Name, "Name"), (GroupSorts.Joined, "Joined"));
        private readonly PagedList<GroupInvitationInfo> _invitations;
        private readonly PagedList<GroupJoinRequestInfo> _joinRequests;
        private readonly ReactiveProperty<bool> _isEditOpen = new(false);
        private readonly ReactiveProperty<bool> _isInviteOpen = new(false);
        private readonly ReactiveProperty<bool> _isJoinOpen = new(false);
        private readonly ReactiveProperty<GroupMemberInfo> _managing = new(null);
        private string _groupId;
        private string _myPlayerId;

        public ReadOnlyReactiveProperty<GroupInfo> Group => _group;

        // The group's chat (members only).
        public void OpenChat()
        {
            if (_group.Value is { } group && _myRole.Value != null)
                OpenGroupChatAsync(group.Id).Forget();
        }
        // Owner, Admin, Member, or null when the player is not a member.
        public ReadOnlyReactiveProperty<string> MyRole => _myRole;
        public ReadOnlyReactiveProperty<GroupDetailTab> Tab => _tab;
        // In the member sort order (by role by default: owner, admins, members); page by page.
        public PagedList<GroupMemberInfo> Members => _members;
        // Pending, newest first (owner and admins only).
        public PagedList<GroupInvitationInfo> Invitations => _invitations;
        public PagedList<GroupJoinRequestInfo> JoinRequests => _joinRequests;
        public ReadOnlyReactiveProperty<bool> IsEditOpen => _isEditOpen;
        // The "Invite" dialog (owner and admins).
        public ReadOnlyReactiveProperty<bool> IsInviteOpen => _isInviteOpen;
        // The "Request to join" dialog (non-members of a public group).
        public ReadOnlyReactiveProperty<bool> IsJoinOpen => _isJoinOpen;
        // The member shown in the member dialog, or null when it is closed.
        public ReadOnlyReactiveProperty<GroupMemberInfo> ManagingMember => _managing;
        // The role chosen in the member dialog: true for Admin.
        public ReactiveProperty<bool> ManageAsAdmin { get; } = new(false);

        public ReactiveProperty<string> EditName { get; } = new(string.Empty);
        public ReactiveProperty<string> EditDescription { get; } = new(string.Empty);
        public ReactiveProperty<bool> EditPrivate { get; } = new(false);
        public ReactiveProperty<string> InviteeId { get; } = new(string.Empty);
        public ReactiveProperty<string> InviteMessage { get; } = new(string.Empty);
        // Sent with "Request to join" by a player who is not a member yet.
        public ReactiveProperty<string> JoinMessage { get; } = new(string.Empty);

        public string MyPlayerId => _myPlayerId;
        public bool IsOwner => _myRole.Value == GroupRoleNames.Owner;
        public bool CanManage => GroupRoleNames.CanManage(_myRole.Value);

        public GroupDetailPageViewModel()
        {
            _members = new PagedList<GroupMemberInfo>((cursor, token) =>
                GroupApi.ListMembersAsync(_groupId, cursor, sort: _memberSort.Value, cancellationToken: token));
            _invitations = new PagedList<GroupInvitationInfo>((cursor, token) =>
                GroupApi.ListGroupInvitationsAsync(_groupId, cursor, cancellationToken: token));
            _joinRequests = new PagedList<GroupJoinRequestInfo>((cursor, token) =>
                GroupApi.ListGroupJoinRequestsAsync(_groupId, cursor, cancellationToken: token));
            Disposables.Add(_group);
            Disposables.Add(_myRole);
            Disposables.Add(_tab);
            Disposables.Add(_members);
            Disposables.Add(_invitations);
            Disposables.Add(_joinRequests);
            Disposables.Add(_isEditOpen);
            Disposables.Add(_isInviteOpen);
            Disposables.Add(_isJoinOpen);
            Disposables.Add(_managing);
            Disposables.Add(ManageAsAdmin);
            Disposables.Add(EditName);
            Disposables.Add(EditDescription);
            Disposables.Add(EditPrivate);
            Disposables.Add(InviteeId);
            Disposables.Add(InviteMessage);
            Disposables.Add(JoinMessage);
            Disposables.Add(_memberSort);
            ShowSort();
        }

        // Only the members tab can be sorted.
        protected override SortChoice CurrentSort => _tab.Value == GroupDetailTab.Members ? _memberSort : null;

        protected override async UniTask ReloadForSortAsync() => await LoadAsync(token => _members.ReloadAsync(token));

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
            await LoadAsync(async token =>
            {
                _myPlayerId ??= (await AuthService.Instance.GetPlayerSessionAsync(cancellationToken: token))?.PlayerId;
                var group = await GroupApi.GetGroupAsync(_groupId, token);
                _group.Value = group;
                // Set before the members load, so their rows show the right actions.
                _myRole.Value = group.MyRole;
                await _members.ReloadAsync(token);

                if (!CanManage && _tab.Value != GroupDetailTab.Members)
                {
                    _tab.Value = GroupDetailTab.Members;
                    ShowSort();
                }
                await LoadTabAsync(token);
            });
        }

        public void ShowTab(GroupDetailTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab || (tab != GroupDetailTab.Members && !CanManage))
                return;
            _tab.Value = tab;
            ShowSort();
            LoadAsync(LoadTabAsync).Forget();
        }

        private async UniTask LoadTabAsync(System.Threading.CancellationToken token)
        {
            switch (_tab.Value)
            {
                case GroupDetailTab.Invitations:
                    await _invitations.ReloadAsync(token);
                    break;
                case GroupDetailTab.JoinRequests:
                    await _joinRequests.ReloadAsync(token);
                    break;
            }
        }

        // The list of the current tab, for the page's list view.
        public void LoadMore()
        {
            switch (_tab.Value)
            {
                case GroupDetailTab.Members when _members.CanLoadMore:
                    LoadMoreAsync(_members).Forget();
                    break;
                case GroupDetailTab.Invitations when _invitations.CanLoadMore:
                    LoadMoreAsync(_invitations).Forget();
                    break;
                case GroupDetailTab.JoinRequests when _joinRequests.CanLoadMore:
                    LoadMoreAsync(_joinRequests).Forget();
                    break;
            }
        }

        // ---- Group ----

        // The "Edit group" dialog, filled with the group's current values.
        public void OpenEdit()
        {
            if (_group.Value is not { } group)
                return;
            EditName.Value = group.Name;
            EditDescription.Value = group.Description;
            EditPrivate.Value = group.IsPrivate;
            _isEditOpen.Value = true;
        }

        public void CloseEdit() => _isEditOpen.Value = false;

        public void OpenInvite() => _isInviteOpen.Value = true;

        public void CloseInvite() => _isInviteOpen.Value = false;

        public void OpenJoin() => _isJoinOpen.Value = true;

        public void CloseJoin() => _isJoinOpen.Value = false;

        public async UniTask SaveEditAsync()
        {
            var group = _group.Value;
            if (group == null)
                return;
            var name = EditName.Value?.Trim() ?? string.Empty;
            var description = EditDescription.Value?.Trim() ?? string.Empty;
            if (name.Length < GroupApi.NameMinLength || name.Length > GroupApi.NameMaxLength)
            {
                ShowError($"The group name must be {GroupApi.NameMinLength}-{GroupApi.NameMaxLength} characters.");
                return;
            }

            var visibility = EditPrivate.Value ? GroupVisibility.Private : GroupVisibility.Public;
            if (name == group.Name && description == group.Description && visibility == group.Visibility)
            {
                _isEditOpen.Value = false;
                return;
            }

            if (await RunAsync(token => GroupApi.UpdateGroupAsync(_groupId,
                    name == group.Name ? null : name,
                    description == group.Description ? null : description,
                    visibility == group.Visibility ? null : visibility, token)))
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
            var message = JoinMessage.Value?.Trim();
            if (await RunAsync(token => GroupApi.RequestToJoinAsync(_groupId, message, token)))
            {
                JoinMessage.Value = string.Empty;
                _isJoinOpen.Value = false;
            }
        }

        // ---- Members ----

        public bool CanRemove(GroupMemberInfo member) =>
            member.PlayerId != _myPlayerId && member.Role != GroupRoleNames.Owner &&
            (IsOwner || (CanManage && member.Role == GroupRoleNames.Member));

        public bool CanChangeRole(GroupMemberInfo member) => IsOwner && member.Role != GroupRoleNames.Owner;

        public bool CanManageMember(GroupMemberInfo member) => CanChangeRole(member) || CanRemove(member);

        // The member dialog: role (owner only), make owner and remove.
        public void OpenMember(GroupMemberInfo member)
        {
            ManageAsAdmin.Value = member.Role == GroupRoleNames.Admin;
            _managing.Value = member;
        }

        public void CloseMember() => _managing.Value = null;

        // Applies the role chosen in the member dialog; just closes it when the role did not change.
        public async UniTask SaveMemberRoleAsync()
        {
            if (_managing.Value is not { } member)
                return;
            var role = ManageAsAdmin.Value ? GroupRoleNames.Admin : GroupRoleNames.Member;
            if (role == member.Role)
            {
                CloseMember();
                return;
            }
            if (await RunAsync(token => GroupApi.SetMemberRoleAsync(_groupId, member.PlayerId, role, token)))
                await AfterMemberChangeAsync();
        }

        public async UniTask RemoveManagedMemberAsync()
        {
            if (_managing.Value is not { } member)
                return;
            if (await RunAsync(token => GroupApi.RemoveMemberAsync(_groupId, member.PlayerId, token)))
                await AfterMemberChangeAsync();
        }

        public async UniTask TransferOwnershipToManagedMemberAsync()
        {
            if (_managing.Value is not { } member)
                return;
            if (await RunAsync(token => GroupApi.TransferOwnershipAsync(_groupId, member.PlayerId, token)))
                await AfterMemberChangeAsync();
        }

        private async UniTask AfterMemberChangeAsync()
        {
            CloseMember();
            await AfterChangeAsync();
        }

        // ---- Invitations ----

        public async UniTask InviteAsync(bool asAdmin)
        {
            var id = InviteeId.Value?.Trim() ?? string.Empty;
            if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty)
            {
                ShowError("Enter the player ID of the person you want to invite.");
                return;
            }

            var message = InviteMessage.Value?.Trim();
            if (await RunAsync(token => GroupApi.InviteAsync(_groupId, guid.ToString("D"),
                    asAdmin ? GroupRoleNames.Admin : GroupRoleNames.Member, message, token)))
            {
                InviteeId.Value = string.Empty;
                InviteMessage.Value = string.Empty;
                _isInviteOpen.Value = false;
                if (_tab.Value == GroupDetailTab.Invitations)
                    await LoadAsync(LoadTabAsync);
            }
        }

        public async UniTask CancelInvitationAsync(GroupInvitationInfo invitation)
        {
            if (await RunAsync(token => GroupApi.CancelInvitationAsync(invitation.Id, token)))
                _invitations.RemoveAll(item => item.Id == invitation.Id);
        }

        // ---- Join requests ----

        public async UniTask AcceptJoinRequestAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.AcceptJoinRequestAsync(request.Id, token)))
            {
                _joinRequests.RemoveAll(item => item.Id == request.Id);
                await AfterChangeAsync();
            }
        }

        public async UniTask RejectJoinRequestAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.RejectJoinRequestAsync(request.Id, token)))
                _joinRequests.RemoveAll(item => item.Id == request.Id);
        }

        // ---- Helpers ----

        // Reloads this page and tells other pages (the group list) to reload.
        private async UniTask AfterChangeAsync()
        {
            GroupApi.NotifyChanged();
            await RefreshAsync();
        }

        private void CloseAfterChange()
        {
            GroupApi.NotifyChanged();
            Back();
        }
    }
}
