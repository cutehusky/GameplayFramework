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
    // Prefab page (Prefabs/Pages/GroupInboxPage); opened with UIManager.ShowPage<GroupInboxPage>().
    // Invitations received (accept/reject) and the player's own join requests (cancel).
    public class GroupInboxPage : UIViewPage<GroupInboxPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("Tabs")]
        [SerializeField] private Button invitationsTab;
        [SerializeField] private Button requestsTab;

        [Header("List")]
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private GroupInvitationRow invitationRowPrefab;
        [SerializeField] private GroupJoinRequestRow joinRequestRowPrefab;

        private readonly List<ListRow> _rows = new();
        private bool _bound;

        protected override void Bind()
        {
            ViewModel.Tab.Subscribe(tab =>
            {
                UIUtil.SetTabSelected(invitationsTab, tab == GroupInboxTab.Invitations);
                UIUtil.SetTabSelected(requestsTab, tab == GroupInboxTab.JoinRequests);
                Render();
            }).AddTo(this);
            ViewModel.Invitations.Subscribe(_ => Render()).AddTo(this);
            ViewModel.JoinRequests.Subscribe(_ => Render()).AddTo(this);
            statusLabel.BindStatus(ViewModel.Status, this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                invitationsTab.interactable = !busy;
                requestsTab.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            invitationsTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowTab(GroupInboxTab.Invitations)).AddTo(this);
            requestsTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowTab(GroupInboxTab.JoinRequests)).AddTo(this);
            _bound = true;
            Render();
        }

        private void Render()
        {
            if (!_bound)
                return;
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            if (ViewModel.Tab.CurrentValue == GroupInboxTab.Invitations)
                RenderInvitations(ViewModel.Invitations.CurrentValue);
            else
                RenderJoinRequests(ViewModel.JoinRequests.CurrentValue);
        }

        private void RenderInvitations(IReadOnlyList<GroupInvitationInfo> invitations)
        {
            emptyLabel.text = "No pending group invitations.";
            emptyLabel.gameObject.SetActive(invitations.Count == 0);
            foreach (var invitation in invitations)
            {
                var row = AddRow(invitationRowPrefab);
                row.SetContent(invitation.GroupName,
                    $"{UIUtil.EscapeRichText(invitation.GroupName)}  <size=75%><b><color=#FFBD74>as {invitation.Role}</color></b></size>",
                    $"from {UIUtil.EscapeRichText(invitation.InviterName)} · {Date(invitation.CreatedAt)}{Quote(invitation.Message)}");
                row.WithdrawButton.gameObject.SetActive(false);

                var item = invitation;
                row.ViewButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(item.GroupId)).AddTo(row);
                row.AcceptButton.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptAsync(item).Forget()).AddTo(row);
                row.DeclineButton.OnClickAsObservable().Subscribe(_ => ViewModel.RejectAsync(item).Forget()).AddTo(row);
            }
        }

        private void RenderJoinRequests(IReadOnlyList<GroupJoinRequestInfo> requests)
        {
            emptyLabel.text = "You have no pending join requests.";
            emptyLabel.gameObject.SetActive(requests.Count == 0);
            foreach (var request in requests)
            {
                var row = AddRow(joinRequestRowPrefab);
                row.SetContent(request.GroupName, UIUtil.EscapeRichText(request.GroupName),
                    $"sent {Date(request.CreatedAt)}{Quote(request.Message)}");
                row.AcceptButton.gameObject.SetActive(false);
                row.RejectButton.gameObject.SetActive(false);

                var item = request;
                row.ViewButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(item.GroupId)).AddTo(row);
                row.CancelButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelAsync(item).Forget()).AddTo(row);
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
