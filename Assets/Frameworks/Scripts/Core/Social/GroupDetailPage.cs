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
    // Built in code; opened with UIManager.ShowPage<GroupDetailPage>().Open(groupId).
    // Members (with role actions), and for the owner/admins: edit, invite, invitations and join requests.
    public class GroupDetailPage : UIViewPage<GroupDetailPageViewModel>
    {
        private readonly List<Selectable> _rowButtons = new();
        private RectTransform _list;
        private TMP_Text _emptyLabel;

        public void Open(string groupId) => ViewModel.Open(groupId);

        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject, spacing: 10);

            var header = UIBuilder.Row(root, 56);
            var backButton = UIBuilder.Button(header, "Back", 120, color: UIBuilder.SecondaryColor);
            var title = UIBuilder.Label(header, "Group", 34, FontStyles.Bold, flexible: true);
            var refreshButton = UIBuilder.Button(header, "Refresh", 140, color: UIBuilder.SecondaryColor);

            var info = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            info.richText = true;
            UIBuilder.Size(info, height: 52);

            // Group actions, shown by role.
            var actions = UIBuilder.Row(root, 48);
            var editToggle = UIBuilder.Button(actions, "Edit", 120, color: UIBuilder.SecondaryColor);
            var leaveButton = UIBuilder.Button(actions, "Leave group", 170, color: UIBuilder.DangerColor);
            var deleteButton = UIBuilder.Button(actions, "Delete group", 180, color: UIBuilder.DangerColor);
            var joinButton = UIBuilder.Button(actions, "Request to join", 200);

            var editForm = UIBuilder.Row(root, 64, background: UIBuilder.RowColor, padding: 12);
            var nameInput = UIBuilder.Input(editForm, "Group name", 44);
            nameInput.characterLimit = GroupApi.NameMaxLength;
            var descriptionInput = UIBuilder.Input(editForm, "Description", 44);
            descriptionInput.characterLimit = GroupApi.DescriptionMaxLength;
            var saveButton = UIBuilder.Button(editForm, "Save", 110, 44);

            // Invite form (owner/admin); the message field doubles as the join-request message for non-members.
            var inviteRow = UIBuilder.Row(root, 52);
            var inviteeInput = UIBuilder.Input(inviteRow, "Player ID to invite…", 48);
            var inviteButton = UIBuilder.Button(inviteRow, "Invite", 120, 48);
            var inviteAdminButton = UIBuilder.Button(inviteRow, "Invite as admin", 190, 48, UIBuilder.SecondaryColor);
            var messageInput = UIBuilder.Input(root, "Message (optional)", 48);
            messageInput.characterLimit = GroupApi.MessageMaxLength;

            var tabs = UIBuilder.Row(root, 48);
            var membersTab = UIBuilder.Button(tabs, "Members", 160);
            var invitationsTab = UIBuilder.Button(tabs, "Invitations", 170);
            var requestsTab = UIBuilder.Button(tabs, "Join requests", 190);

            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            _list = UIBuilder.ScrollList(root);
            _emptyLabel = UIBuilder.Label(_list, string.Empty, 20, color: UIBuilder.MutedTextColor);

            BindInput(nameInput, ViewModel.EditName);
            BindInput(descriptionInput, ViewModel.EditDescription);
            BindInput(inviteeInput, ViewModel.InviteeId);
            BindInput(messageInput, ViewModel.InviteMessage);

            ViewModel.Group.Subscribe(group =>
            {
                title.text = group == null ? "Group" : UIBuilder.EscapeRichText(group.Name);
                info.text = group == null
                    ? "Loading…"
                    : $"{group.MemberCount}/{group.MaxMembers} members · Owner: {UIBuilder.EscapeRichText(group.OwnerName)}\n" +
                      UIBuilder.EscapeRichText(group.Description);
            }).AddTo(this);
            ViewModel.MyRole.Subscribe(role =>
            {
                var member = role != null;
                var owner = role == GroupRoleNames.Owner;
                var manage = GroupRoleNames.CanManage(role);
                editToggle.gameObject.SetActive(manage);
                leaveButton.gameObject.SetActive(member && !owner);
                deleteButton.gameObject.SetActive(owner);
                joinButton.gameObject.SetActive(!member);
                inviteRow.gameObject.SetActive(manage);
                inviteAdminButton.gameObject.SetActive(owner);
                messageInput.gameObject.SetActive(manage || !member);
                invitationsTab.gameObject.SetActive(manage);
                requestsTab.gameObject.SetActive(manage);
                RenderCurrentTab();
            }).AddTo(this);
            ViewModel.IsEditOpen.Subscribe(editForm.gameObject.SetActive).AddTo(this);
            ViewModel.Tab.Subscribe(tab =>
            {
                UIBuilder.SetTabSelected(membersTab, tab == GroupDetailTab.Members);
                UIBuilder.SetTabSelected(invitationsTab, tab == GroupDetailTab.Invitations);
                UIBuilder.SetTabSelected(requestsTab, tab == GroupDetailTab.JoinRequests);
                RenderCurrentTab();
            }).AddTo(this);
            ViewModel.Members.Subscribe(_ => RenderIf(GroupDetailTab.Members)).AddTo(this);
            ViewModel.Invitations.Subscribe(_ => RenderIf(GroupDetailTab.Invitations)).AddTo(this);
            ViewModel.JoinRequests.Subscribe(_ => RenderIf(GroupDetailTab.JoinRequests)).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[]
                         {
                             refreshButton, editToggle, leaveButton, deleteButton, joinButton, saveButton,
                             inviteButton, inviteAdminButton, membersTab, invitationsTab, requestsTab
                         })
                    button.interactable = !busy;
                foreach (var button in _rowButtons)
                    button.interactable = !busy;
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            editToggle.OnClickAsObservable().Subscribe(_ => ViewModel.ToggleEdit()).AddTo(this);
            saveButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveEditAsync().Forget()).AddTo(this);
            UIBuilder.OnConfirmedClick(leaveButton, () => ViewModel.LeaveAsync().Forget(), this);
            UIBuilder.OnConfirmedClick(deleteButton, () => ViewModel.DeleteAsync().Forget(), this);
            joinButton.OnClickAsObservable().Subscribe(_ => ViewModel.RequestToJoinAsync().Forget()).AddTo(this);
            inviteButton.OnClickAsObservable().Subscribe(_ => ViewModel.InviteAsync(false).Forget()).AddTo(this);
            inviteAdminButton.OnClickAsObservable().Subscribe(_ => ViewModel.InviteAsync(true).Forget()).AddTo(this);
            membersTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.Members)).AddTo(this);
            invitationsTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.Invitations)).AddTo(this);
            requestsTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupDetailTab.JoinRequests)).AddTo(this);
        }

        private void RenderIf(GroupDetailTab tab)
        {
            if (ViewModel.Tab.CurrentValue == tab)
                RenderCurrentTab();
        }

        private void RenderCurrentTab()
        {
            if (_list == null)
                return;
            _rowButtons.Clear();
            UIBuilder.ClearExcept(_list, _emptyLabel.gameObject);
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
            _emptyLabel.text = "No members.";
            _emptyLabel.gameObject.SetActive(members.Count == 0);
            foreach (var member in members)
            {
                var row = NewRow(out var label);
                var you = member.PlayerId == ViewModel.MyPlayerId ? " (you)" : string.Empty;
                label.text = $"{UIBuilder.EscapeRichText(member.Name)}{you}  <size=75%><b>{member.Role}</b></size>\n" +
                             $"<size=70%><color=#A6ABB8>{member.PlayerId} · joined {Date(member.JoinedAt)}</color></size>";

                var item = member;
                if (ViewModel.CanChangeRole(member))
                {
                    var role = RowButton(row, member.Role == GroupRoleNames.Admin ? "Make member" : "Make admin", 160,
                        UIBuilder.SecondaryColor);
                    role.OnClickAsObservable().Subscribe(_ => ViewModel.ToggleAdminAsync(item).Forget()).AddTo(row);
                    var transfer = RowButton(row, "Make owner", 150, UIBuilder.SecondaryColor);
                    UIBuilder.OnConfirmedClick(transfer, () => ViewModel.TransferOwnershipAsync(item).Forget(), this,
                        "Confirm owner?");
                }
                if (ViewModel.CanRemove(member))
                {
                    var remove = RowButton(row, "Remove", 120, UIBuilder.DangerColor);
                    UIBuilder.OnConfirmedClick(remove, () => ViewModel.RemoveAsync(item).Forget(), this, "Confirm?");
                }
            }
        }

        private void RenderInvitations(IReadOnlyList<GroupInvitationInfo> invitations)
        {
            _emptyLabel.text = "No pending invitations.";
            _emptyLabel.gameObject.SetActive(invitations.Count == 0);
            foreach (var invitation in invitations)
            {
                var row = NewRow(out var label);
                label.text = $"{UIBuilder.EscapeRichText(invitation.InviteeName)}  <size=75%><b>as {invitation.Role}</b></size>\n" +
                             $"<size=70%><color=#A6ABB8>by {UIBuilder.EscapeRichText(invitation.InviterName)} · {Date(invitation.CreatedAt)}" +
                             $"{Quote(invitation.Message)}</color></size>";
                var item = invitation;
                var cancel = RowButton(row, "Withdraw", 130, UIBuilder.SecondaryColor);
                cancel.OnClickAsObservable().Subscribe(_ => ViewModel.CancelInvitationAsync(item).Forget()).AddTo(row);
            }
        }

        private void RenderJoinRequests(IReadOnlyList<GroupJoinRequestInfo> requests)
        {
            _emptyLabel.text = "No pending join requests.";
            _emptyLabel.gameObject.SetActive(requests.Count == 0);
            foreach (var request in requests)
            {
                var row = NewRow(out var label);
                label.text = $"{UIBuilder.EscapeRichText(request.RequesterName)}\n" +
                             $"<size=70%><color=#A6ABB8>{request.RequesterId} · {Date(request.CreatedAt)}" +
                             $"{Quote(request.Message)}</color></size>";
                var item = request;
                var accept = RowButton(row, "Accept", 120, UIBuilder.ButtonColor);
                accept.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptJoinRequestAsync(item).Forget()).AddTo(row);
                var reject = RowButton(row, "Reject", 120, UIBuilder.SecondaryColor);
                reject.OnClickAsObservable().Subscribe(_ => ViewModel.RejectJoinRequestAsync(item).Forget()).AddTo(row);
            }
        }

        private RectTransform NewRow(out TMP_Text label)
        {
            var row = UIBuilder.Row(_list, 76, background: UIBuilder.RowColor, padding: 16);
            label = UIBuilder.Label(row, string.Empty, 22, flexible: true);
            label.richText = true;
            UIBuilder.Size(label, height: 60, flexibleWidth: 1);
            return row;
        }

        private Button RowButton(RectTransform row, string text, float width, Color color)
        {
            var button = UIBuilder.Button(row, text, width, 44, color);
            button.interactable = !ViewModel.IsBusy.CurrentValue;
            _rowButtons.Add(button);
            return button;
        }

        private static string Date(long unixMs) =>
            DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime.ToString("g");

        private static string Quote(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : $"\n<i>“{UIBuilder.EscapeRichText(message)}”</i>";

        private void BindInput(TMP_InputField field, ReactiveProperty<string> value)
        {
            field.OnValueChangedAsObservable().Subscribe(text => value.Value = text).AddTo(this);
            value.Subscribe(field.SetTextWithoutNotify).AddTo(this);
        }
    }
}
