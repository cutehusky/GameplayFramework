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
    // Built in code; opened with UIManager.ShowPage<GroupInboxPage>().
    // Invitations received (accept/reject) and the player's own join requests (cancel).
    public class GroupInboxPage : UIViewPage<GroupInboxPageViewModel>
    {
        private readonly List<Selectable> _rowButtons = new();
        private RectTransform _list;
        private TMP_Text _emptyLabel;

        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject);

            var header = UIBuilder.Row(root, 56);
            var backButton = UIBuilder.Button(header, "Back", 120, color: UIBuilder.SecondaryColor);
            UIBuilder.Label(header, "Group invitations", 36, FontStyles.Bold, flexible: true);
            var refreshButton = UIBuilder.Button(header, "Refresh", 140, color: UIBuilder.SecondaryColor);

            var tabs = UIBuilder.Row(root, 48);
            var invitationsTab = UIBuilder.Button(tabs, "Invitations", 180);
            var requestsTab = UIBuilder.Button(tabs, "My join requests", 220);

            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            _list = UIBuilder.ScrollList(root);
            _emptyLabel = UIBuilder.Label(_list, string.Empty, 20, color: UIBuilder.MutedTextColor);

            ViewModel.Tab.Subscribe(tab =>
            {
                UIBuilder.SetTabSelected(invitationsTab, tab == GroupInboxTab.Invitations);
                UIBuilder.SetTabSelected(requestsTab, tab == GroupInboxTab.JoinRequests);
                Render();
            }).AddTo(this);
            ViewModel.Invitations.Subscribe(_ => Render()).AddTo(this);
            ViewModel.JoinRequests.Subscribe(_ => Render()).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                invitationsTab.interactable = !busy;
                requestsTab.interactable = !busy;
                foreach (var button in _rowButtons)
                    button.interactable = !busy;
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            invitationsTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowTab(GroupInboxTab.Invitations)).AddTo(this);
            requestsTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowTab(GroupInboxTab.JoinRequests)).AddTo(this);
        }

        private void Render()
        {
            if (_list == null)
                return;
            _rowButtons.Clear();
            UIBuilder.ClearExcept(_list, _emptyLabel.gameObject);
            if (ViewModel.Tab.CurrentValue == GroupInboxTab.Invitations)
                RenderInvitations(ViewModel.Invitations.CurrentValue);
            else
                RenderJoinRequests(ViewModel.JoinRequests.CurrentValue);
        }

        private void RenderInvitations(IReadOnlyList<GroupInvitationInfo> invitations)
        {
            _emptyLabel.text = "No pending group invitations.";
            _emptyLabel.gameObject.SetActive(invitations.Count == 0);
            foreach (var invitation in invitations)
            {
                var row = NewRow(out var label);
                label.text = $"{UIBuilder.EscapeRichText(invitation.GroupName)}  <size=75%><b>as {invitation.Role}</b></size>\n" +
                             $"<size=70%><color=#A6ABB8>from {UIBuilder.EscapeRichText(invitation.InviterName)} · " +
                             $"{Date(invitation.CreatedAt)}{Quote(invitation.Message)}</color></size>";

                var item = invitation;
                var open = RowButton(row, "View", 100, UIBuilder.SecondaryColor);
                open.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(item.GroupId)).AddTo(row);
                var accept = RowButton(row, "Accept", 120, UIBuilder.ButtonColor);
                accept.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptAsync(item).Forget()).AddTo(row);
                var reject = RowButton(row, "Decline", 120, UIBuilder.SecondaryColor);
                reject.OnClickAsObservable().Subscribe(_ => ViewModel.RejectAsync(item).Forget()).AddTo(row);
            }
        }

        private void RenderJoinRequests(IReadOnlyList<GroupJoinRequestInfo> requests)
        {
            _emptyLabel.text = "You have no pending join requests.";
            _emptyLabel.gameObject.SetActive(requests.Count == 0);
            foreach (var request in requests)
            {
                var row = NewRow(out var label);
                label.text = $"{UIBuilder.EscapeRichText(request.GroupName)}\n" +
                             $"<size=70%><color=#A6ABB8>sent {Date(request.CreatedAt)}{Quote(request.Message)}</color></size>";

                var item = request;
                var open = RowButton(row, "View", 100, UIBuilder.SecondaryColor);
                open.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(item.GroupId)).AddTo(row);
                var cancel = RowButton(row, "Cancel", 120, UIBuilder.SecondaryColor);
                cancel.OnClickAsObservable().Subscribe(_ => ViewModel.CancelAsync(item).Forget()).AddTo(row);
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
    }
}
