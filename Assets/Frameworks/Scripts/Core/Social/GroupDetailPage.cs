using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/GroupDetailPage); opened with UIManager.ShowPage<GroupDetailPage>().Open(groupId).
    // Members (with role actions), and for the owner/admins: edit, invite, invitations and join requests.
    public class GroupDetailPage : BackendPage<GroupDetailPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private Button refreshButton;

        [Header("Group card")]
        [SerializeField] private TMP_Text avatarLabel;
        [SerializeField] private TMP_Text infoLabel;
        [SerializeField] private TMP_Text descriptionLabel;
        [SerializeField] private Button editToggleButton;
        [SerializeField] private Button inviteOpenButton;
        [SerializeField] private Button leaveButton;
        [SerializeField] private Button deleteButton;
        [SerializeField] private Button joinButton;
        [Tooltip("Optional: opens the group's chat; members only.")]
        [SerializeField] private Button chatButton;

        [Header("Edit form")]
        [SerializeField] private ModalDialog editDialog;
        [SerializeField] private TMP_InputField nameInput;
        [SerializeField] private TMP_InputField descriptionInput;
        [FormerlySerializedAs("visibilityPicker")] [SerializeField] private ChoicePicker visibilityPicker;
        [SerializeField] private Button saveButton;

        // Invite (owner/admin); the message field doubles as the join-request message for non-members.
        [Header("Invite / message")]
        // "Request to join" dialog, for non-members of a public group.
        [SerializeField] private ModalDialog joinDialog;
        [SerializeField] private TMP_InputField joinMessageInput;
        [SerializeField] private Button sendJoinButton;
        [SerializeField] private ModalDialog inviteDialog;
        [SerializeField] private TMP_InputField inviteeInput;
        [SerializeField] private TMP_InputField messageInput;
        [SerializeField] private Button inviteButton;
        [SerializeField] private Button inviteAdminButton;

        [Header("Tabs")]
        [SerializeField] private Button membersTab;
        [SerializeField] private Button invitationsTab;
        [SerializeField] private Button requestsTab;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private GroupMemberRow memberRowPrefab;

        [Header("Member dialog")]
        [SerializeField] private ModalDialog memberDialog;
        [SerializeField] private TMP_Text memberInfoLabel;
        [SerializeField] private ChoicePicker memberRolePicker;
        [SerializeField] private Button memberSaveButton;
        [SerializeField] private Button memberOwnerButton;
        [SerializeField] private Button memberRemoveButton;
        [SerializeField] private GroupInvitationRow invitationRowPrefab;
        [SerializeField] private GroupJoinRequestRow joinRequestRowPrefab;

        private bool _bound;

        public void Open(string groupId) => ViewModel.Open(groupId);

        protected override void BindPage()
        {
            nameInput.characterLimit = GroupApi.NameMaxLength;
            descriptionInput.characterLimit = GroupApi.DescriptionMaxLength;
            messageInput.characterLimit = GroupApi.MessageMaxLength;
            joinMessageInput.characterLimit = GroupApi.MessageMaxLength;

            nameInput.BindTo(ViewModel.EditName, this);
            descriptionInput.BindTo(ViewModel.EditDescription, this);
            visibilityPicker.Bind(ViewModel.EditPrivate, this);
            inviteeInput.BindTo(ViewModel.InviteeId, this);
            messageInput.BindTo(ViewModel.InviteMessage, this);
            joinMessageInput.BindTo(ViewModel.JoinMessage, this);

            ViewModel.Group.Subscribe(group =>
            {
                titleLabel.text = group == null ? "Group" : UIUtil.EscapeRichText(group.Name);
                avatarLabel.text = UIUtil.Initial(group?.Name);
                infoLabel.text = group == null
                    ? "Loading…"
                    : $"{group.MemberCount}/{group.MaxMembers} members · Owner: {UIUtil.EscapeRichText(group.OwnerName)}"
                      + (group.IsPrivate ? " · Private" : string.Empty);
                descriptionLabel.text = group == null ? string.Empty : UIUtil.EscapeRichText(group.Description);
                descriptionLabel.gameObject.SetActive(!string.IsNullOrEmpty(group?.Description));
            }).AddTo(this);
            // Private groups refuse join requests, so non-members get no "Request to join" there.
            ViewModel.MyRole.CombineLatest(ViewModel.Group, (role, group) => (role, group)).Subscribe(state =>
            {
                var (role, group) = state;
                var member = role != null;
                var owner = role == GroupRoleNames.Owner;
                var manage = GroupRoleNames.CanManage(role);
                editToggleButton.gameObject.SetActive(manage);
                inviteOpenButton.gameObject.SetActive(manage);
                leaveButton.gameObject.SetActive(member && !owner);
                if (chatButton != null)
                    chatButton.gameObject.SetActive(member && group != null);
                deleteButton.gameObject.SetActive(owner);
                var canRequest = !member && group is { IsPrivate: false };
                joinButton.gameObject.SetActive(canRequest);
                if (!canRequest)
                    ViewModel.CloseJoin();
                inviteAdminButton.gameObject.SetActive(owner);
                if (!manage)
                {
                    ViewModel.CloseInvite();
                    ViewModel.CloseEdit();
                    ViewModel.CloseMember();
                }
                invitationsTab.gameObject.SetActive(manage);
                requestsTab.gameObject.SetActive(manage);
                RenderCurrentTab();
            }).AddTo(this);
            if (chatButton != null)
                chatButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenChat()).AddTo(this);
            editDialog.Bind(ViewModel.CloseEdit, this);
            ViewModel.IsEditOpen.Subscribe(editDialog.SetOpen).AddTo(this);
            joinDialog.Bind(ViewModel.CloseJoin, this);
            ViewModel.IsJoinOpen.Subscribe(open =>
            {
                joinDialog.SetOpen(open);
                if (open)
                    joinMessageInput.ActivateInputField();
            }).AddTo(this);
            memberRolePicker.Bind(ViewModel.ManageAsAdmin, this);
            memberDialog.Bind(ViewModel.CloseMember, this);
            ViewModel.ManagingMember.Subscribe(member =>
            {
                memberDialog.SetOpen(member != null);
                if (member == null)
                    return;
                memberDialog.SetTitle(UIUtil.EscapeRichText(member.Name));
                memberInfoLabel.text = $"{member.Role} · joined {Date(member.JoinedAt)}";
                var canChangeRole = ViewModel.CanChangeRole(member);
                memberRolePicker.gameObject.SetActive(canChangeRole);
                memberSaveButton.gameObject.SetActive(canChangeRole);
                memberOwnerButton.gameObject.SetActive(canChangeRole);
                memberRemoveButton.gameObject.SetActive(ViewModel.CanRemove(member));
            }).AddTo(this);
            inviteDialog.Bind(ViewModel.CloseInvite, this);
            ViewModel.IsInviteOpen.Subscribe(open =>
            {
                inviteDialog.SetOpen(open);
                if (open)
                    inviteeInput.ActivateInputField();
            }).AddTo(this);
            ViewModel.Tab.Subscribe(tab =>
            {
                UIUtil.SetTabSelected(membersTab, tab == GroupDetailTab.Members);
                UIUtil.SetTabSelected(invitationsTab, tab == GroupDetailTab.Invitations);
                UIUtil.SetTabSelected(requestsTab, tab == GroupDetailTab.JoinRequests);
                RenderCurrentTab();
            }).AddTo(this);
            ViewModel.Members.Items.Subscribe(_ => RenderIf(GroupDetailTab.Members)).AddTo(this);
            ViewModel.Invitations.Items.Subscribe(_ => RenderIf(GroupDetailTab.Invitations)).AddTo(this);
            ViewModel.JoinRequests.Items.Subscribe(_ => RenderIf(GroupDetailTab.JoinRequests)).AddTo(this);
            ViewModel.Members.IsLoadingMore.Subscribe(_ => UpdateLoadingMore()).AddTo(this);
            ViewModel.Invitations.IsLoadingMore.Subscribe(_ => UpdateLoadingMore()).AddTo(this);
            ViewModel.JoinRequests.IsLoadingMore.Subscribe(_ => UpdateLoadingMore()).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[]
                         {
                             refreshButton, editToggleButton, leaveButton, deleteButton, joinButton, saveButton,
                             inviteButton, inviteAdminButton, sendJoinButton, memberSaveButton, memberOwnerButton,
                             memberRemoveButton, membersTab, invitationsTab, requestsTab
                         })
                    button.interactable = !busy;
                if (chatButton != null)
                    chatButton.interactable = !busy;
                list.RefreshVisible();
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            editToggleButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenEdit()).AddTo(this);
            inviteOpenButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenInvite()).AddTo(this);
            saveButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveEditAsync().Forget()).AddTo(this);
            UIUtil.OnConfirmedClick(leaveButton, () => ViewModel.LeaveAsync().Forget(), this);
            UIUtil.OnConfirmedClick(deleteButton, () => ViewModel.DeleteAsync().Forget(), this);
            joinButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenJoin()).AddTo(this);
            sendJoinButton.OnClickAsObservable().Subscribe(_ => ViewModel.RequestToJoinAsync().Forget()).AddTo(this);
            joinMessageInput.onSubmit.AddListener(_ => ViewModel.RequestToJoinAsync().Forget());
            memberSaveButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveMemberRoleAsync().Forget()).AddTo(this);
            UIUtil.OnConfirmedClick(memberOwnerButton, () => ViewModel.TransferOwnershipToManagedMemberAsync().Forget(),
                this, "Tap again to make owner");
            UIUtil.OnConfirmedClick(memberRemoveButton, () => ViewModel.RemoveManagedMemberAsync().Forget(), this,
                "Tap again to remove");
            inviteButton.OnClickAsObservable().Subscribe(_ => ViewModel.InviteAsync(false).Forget()).AddTo(this);
            inviteAdminButton.OnClickAsObservable().Subscribe(_ => ViewModel.InviteAsync(true).Forget()).AddTo(this);
            membersTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.Members)).AddTo(this);
            invitationsTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.Invitations)).AddTo(this);
            requestsTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.JoinRequests)).AddTo(this);
            _bound = true;
            RenderCurrentTab();
        }

        private void RenderIf(GroupDetailTab tab)
        {
            if (ViewModel.Tab.CurrentValue == tab)
                RenderCurrentTab();
        }

        private void RenderCurrentTab()
        {
            // The subscriptions above fire while Bind is still wiring; render once everything is bound.
            if (!_bound)
                return;
            switch (ViewModel.Tab.CurrentValue)
            {
                case GroupDetailTab.Members:
                    RenderMembers();
                    break;
                case GroupDetailTab.Invitations:
                    RenderInvitations();
                    break;
                case GroupDetailTab.JoinRequests:
                    RenderJoinRequests();
                    break;
            }
            UpdateLoadingMore();
        }

        private void UpdateLoadingMore() => list.SetLoadingMore(ViewModel.Tab.CurrentValue switch
        {
            GroupDetailTab.Invitations => ViewModel.Invitations.IsLoadingMore.CurrentValue,
            GroupDetailTab.JoinRequests => ViewModel.JoinRequests.IsLoadingMore.CurrentValue,
            _ => ViewModel.Members.IsLoadingMore.CurrentValue,
        });

        private void RenderMembers()
        {
            emptyLabel.text = "No members.";
            SetEmpty(emptyLabel, ViewModel.Members.Items.CurrentValue.Count == 0);
            list.Present(memberRowPrefab, ViewModel.Members, (row, member) =>
            {
                row.BeginBind();
                var you = member.PlayerId == ViewModel.MyPlayerId ? " (you)" : string.Empty;
                row.SetContent(member.Name,
                    $"{UIUtil.EscapeRichText(member.Name)}{you}  <size=75%><b><color=#FFBD74>{member.Role}</color></b></size>",
                    $"{member.PlayerId} · joined {Date(member.JoinedAt)}");
                row.ManageButton.gameObject.SetActive(ViewModel.CanManageMember(member));
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.OnAvatarClick(() => ViewModel.OpenProfile(member.PlayerId));
                row.ManageButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenMember(member)).AddTo(row.Bindings);
            });
        }

        private void RenderInvitations()
        {
            emptyLabel.text = "No pending invitations.";
            SetEmpty(emptyLabel, ViewModel.Invitations.Items.CurrentValue.Count == 0);
            list.Present(invitationRowPrefab, ViewModel.Invitations, (row, invitation) =>
            {
                row.BeginBind();
                row.SetContent(invitation.InviteeName,
                    $"{UIUtil.EscapeRichText(invitation.InviteeName)}  <size=75%><b><color=#FFBD74>as {invitation.Role}</color></b></size>",
                    $"by {UIUtil.EscapeRichText(invitation.InviterName)} · {Date(invitation.CreatedAt)}{Quote(invitation.Message)}");
                row.ViewButton.gameObject.SetActive(false);
                row.AcceptButton.gameObject.SetActive(false);
                row.DeclineButton.gameObject.SetActive(false);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.WithdrawButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.CancelInvitationAsync(invitation).Forget()).AddTo(row.Bindings);
            });
        }

        private void RenderJoinRequests()
        {
            emptyLabel.text = "No pending join requests.";
            SetEmpty(emptyLabel, ViewModel.JoinRequests.Items.CurrentValue.Count == 0);
            list.Present(joinRequestRowPrefab, ViewModel.JoinRequests, (row, request) =>
            {
                row.BeginBind();
                row.SetContent(request.RequesterName, UIUtil.EscapeRichText(request.RequesterName),
                    $"{request.RequesterId} · {Date(request.CreatedAt)}{Quote(request.Message)}");
                row.ViewButton.gameObject.SetActive(false);
                row.CancelButton.gameObject.SetActive(false);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.OnAvatarClick(() => ViewModel.OpenProfile(request.RequesterId));
                row.AcceptButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.AcceptJoinRequestAsync(request).Forget()).AddTo(row.Bindings);
                row.RejectButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.RejectJoinRequestAsync(request).Forget()).AddTo(row.Bindings);
            });
        }

        private static string Date(long unixMs) =>
            DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime.ToString("g");

        private static string Quote(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : $"\n<i>“{UIUtil.EscapeRichText(message)}”</i>";
    }
}
