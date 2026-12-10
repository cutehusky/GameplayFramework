using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/GroupDetailPage); opened with UIManager.ShowPage<GroupDetailPage>().Open(groupId).
    // Members (with role actions), and for the owner/admins: edit, invite, invitations and join requests.
    public class GroupDetailPage : UIViewPage<GroupDetailPageViewModel>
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
        [SerializeField] private Button leaveButton;
        [SerializeField] private Button deleteButton;
        [SerializeField] private Button joinButton;

        [Header("Edit form")]
        [SerializeField] private GameObject editForm;
        [SerializeField] private TMP_InputField nameInput;
        [SerializeField] private TMP_InputField descriptionInput;
        [SerializeField] private Button saveButton;

        // Invite (owner/admin); the message field doubles as the join-request message for non-members.
        [Header("Invite / message")]
        [SerializeField] private GameObject composeBar;
        [SerializeField] private TMP_InputField inviteeInput;
        [SerializeField] private TMP_InputField messageInput;
        [SerializeField] private Button inviteButton;
        [SerializeField] private Button inviteAdminButton;

        [Header("Tabs")]
        [SerializeField] private Button membersTab;
        [SerializeField] private Button invitationsTab;
        [SerializeField] private Button requestsTab;

        [Header("List")]
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private GroupMemberRow memberRowPrefab;
        [SerializeField] private GroupInvitationRow invitationRowPrefab;
        [SerializeField] private GroupJoinRequestRow joinRequestRowPrefab;

        private readonly List<ListRow> _rows = new();
        private bool _bound;

        public void Open(string groupId) => ViewModel.Open(groupId);

        protected override void Bind()
        {
            nameInput.characterLimit = GroupApi.NameMaxLength;
            descriptionInput.characterLimit = GroupApi.DescriptionMaxLength;
            messageInput.characterLimit = GroupApi.MessageMaxLength;

            nameInput.BindTo(ViewModel.EditName, this);
            descriptionInput.BindTo(ViewModel.EditDescription, this);
            inviteeInput.BindTo(ViewModel.InviteeId, this);
            messageInput.BindTo(ViewModel.InviteMessage, this);

            ViewModel.Group.Subscribe(group =>
            {
                titleLabel.text = group == null ? "Group" : UIUtil.EscapeRichText(group.Name);
                avatarLabel.text = UIUtil.Initial(group?.Name);
                infoLabel.text = group == null
                    ? "Loading…"
                    : $"{group.MemberCount}/{group.MaxMembers} members · Owner: {UIUtil.EscapeRichText(group.OwnerName)}";
                descriptionLabel.text = group == null ? string.Empty : UIUtil.EscapeRichText(group.Description);
                descriptionLabel.gameObject.SetActive(!string.IsNullOrEmpty(group?.Description));
            }).AddTo(this);
            ViewModel.MyRole.Subscribe(role =>
            {
                var member = role != null;
                var owner = role == GroupRoleNames.Owner;
                var manage = GroupRoleNames.CanManage(role);
                editToggleButton.gameObject.SetActive(manage);
                leaveButton.gameObject.SetActive(member && !owner);
                deleteButton.gameObject.SetActive(owner);
                joinButton.gameObject.SetActive(!member);
                composeBar.SetActive(manage || !member);
                inviteeInput.gameObject.SetActive(manage);
                inviteButton.gameObject.SetActive(manage);
                inviteAdminButton.gameObject.SetActive(owner);
                invitationsTab.gameObject.SetActive(manage);
                requestsTab.gameObject.SetActive(manage);
                RenderCurrentTab();
            }).AddTo(this);
            ViewModel.IsEditOpen.Subscribe(editForm.SetActive).AddTo(this);
            ViewModel.Tab.Subscribe(tab =>
            {
                UIUtil.SetTabSelected(membersTab, tab == GroupDetailTab.Members);
                UIUtil.SetTabSelected(invitationsTab, tab == GroupDetailTab.Invitations);
                UIUtil.SetTabSelected(requestsTab, tab == GroupDetailTab.JoinRequests);
                RenderCurrentTab();
            }).AddTo(this);
            ViewModel.Members.Subscribe(_ => RenderIf(GroupDetailTab.Members)).AddTo(this);
            ViewModel.Invitations.Subscribe(_ => RenderIf(GroupDetailTab.Invitations)).AddTo(this);
            ViewModel.JoinRequests.Subscribe(_ => RenderIf(GroupDetailTab.JoinRequests)).AddTo(this);
            statusLabel.BindStatus(ViewModel.Status, this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[]
                         {
                             refreshButton, editToggleButton, leaveButton, deleteButton, joinButton, saveButton,
                             inviteButton, inviteAdminButton, membersTab, invitationsTab, requestsTab
                         })
                    button.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            editToggleButton.OnClickAsObservable().Subscribe(_ => ViewModel.ToggleEdit()).AddTo(this);
            saveButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveEditAsync().Forget()).AddTo(this);
            UIUtil.OnConfirmedClick(leaveButton, () => ViewModel.LeaveAsync().Forget(), this);
            UIUtil.OnConfirmedClick(deleteButton, () => ViewModel.DeleteAsync().Forget(), this);
            joinButton.OnClickAsObservable().Subscribe(_ => ViewModel.RequestToJoinAsync().Forget()).AddTo(this);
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
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            switch (ViewModel.Tab.CurrentValue)
            {
                case GroupDetailTab.Members:
                    RenderMembers(ViewModel.Members.CurrentValue);
                    break;
                case GroupDetailTab.Invitations:
                    RenderInvitations(ViewModel.Invitations.CurrentValue);
                    break;
                case GroupDetailTab.JoinRequests:
                    RenderJoinRequests(ViewModel.JoinRequests.CurrentValue);
                    break;
            }
        }

        private void RenderMembers(IReadOnlyList<GroupMemberInfo> members)
        {
            emptyLabel.text = "No members.";
            emptyLabel.gameObject.SetActive(members.Count == 0);
            foreach (var member in members)
            {
                var row = AddRow(memberRowPrefab);
                var you = member.PlayerId == ViewModel.MyPlayerId ? " (you)" : string.Empty;
                row.SetContent(member.Name,
                    $"{UIUtil.EscapeRichText(member.Name)}{you}  <size=75%><b><color=#FFBD74>{member.Role}</color></b></size>",
                    $"{member.PlayerId} · joined {Date(member.JoinedAt)}");

                var item = member;
                row.OnAvatarClick(() => ViewModel.OpenProfile(item.PlayerId));
                var canChangeRole = ViewModel.CanChangeRole(member);
                row.RoleButton.gameObject.SetActive(canChangeRole);
                row.OwnerButton.gameObject.SetActive(canChangeRole);
                row.RemoveButton.gameObject.SetActive(ViewModel.CanRemove(member));
                row.RoleButton.SetText(member.Role == GroupRoleNames.Admin ? "Make member" : "Make admin");
                row.RoleButton.OnClickAsObservable().Subscribe(_ => ViewModel.ToggleAdminAsync(item).Forget()).AddTo(row);
                UIUtil.OnConfirmedClick(row.OwnerButton, () => ViewModel.TransferOwnershipAsync(item).Forget(), row,
                    "Confirm owner?");
                UIUtil.OnConfirmedClick(row.RemoveButton, () => ViewModel.RemoveAsync(item).Forget(), row, "Confirm?");
            }
        }

        private void RenderInvitations(IReadOnlyList<GroupInvitationInfo> invitations)
        {
            emptyLabel.text = "No pending invitations.";
            emptyLabel.gameObject.SetActive(invitations.Count == 0);
            foreach (var invitation in invitations)
            {
                var row = AddRow(invitationRowPrefab);
                row.SetContent(invitation.InviteeName,
                    $"{UIUtil.EscapeRichText(invitation.InviteeName)}  <size=75%><b><color=#FFBD74>as {invitation.Role}</color></b></size>",
                    $"by {UIUtil.EscapeRichText(invitation.InviterName)} · {Date(invitation.CreatedAt)}{Quote(invitation.Message)}");
                row.ViewButton.gameObject.SetActive(false);
                row.AcceptButton.gameObject.SetActive(false);
                row.DeclineButton.gameObject.SetActive(false);
                var item = invitation;
                row.WithdrawButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.CancelInvitationAsync(item).Forget()).AddTo(row);
            }
        }

        private void RenderJoinRequests(IReadOnlyList<GroupJoinRequestInfo> requests)
        {
            emptyLabel.text = "No pending join requests.";
            emptyLabel.gameObject.SetActive(requests.Count == 0);
            foreach (var request in requests)
            {
                var row = AddRow(joinRequestRowPrefab);
                row.SetContent(request.RequesterName, UIUtil.EscapeRichText(request.RequesterName),
                    $"{request.RequesterId} · {Date(request.CreatedAt)}{Quote(request.Message)}");
                row.ViewButton.gameObject.SetActive(false);
                row.CancelButton.gameObject.SetActive(false);
                var item = request;
                row.OnAvatarClick(() => ViewModel.OpenProfile(item.RequesterId));
                row.AcceptButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.AcceptJoinRequestAsync(item).Forget()).AddTo(row);
                row.RejectButton.OnClickAsObservable()
                    .Subscribe(_ => ViewModel.RejectJoinRequestAsync(item).Forget()).AddTo(row);
            }
        }

        private TRow AddRow<TRow>(TRow prefab) where TRow : ListRow
        {
            var row = Instantiate(prefab, listContent);
            row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
            _rows.Add(row);
            return row;
        }

        private static string Date(long unixMs) =>
            DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime.ToString("g");

        private static string Quote(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : $"\n<i>“{UIUtil.EscapeRichText(message)}”</i>";
    }
}
