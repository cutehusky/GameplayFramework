using System;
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
    public class GroupInboxPage : BackendPage<GroupInboxPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("Tabs")]
        [SerializeField] private Button invitationsTab;
        [SerializeField] private Button requestsTab;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private GroupInvitationRow invitationRowPrefab;
        [SerializeField] private GroupJoinRequestRow joinRequestRowPrefab;

        private bool _bound;

        protected override void BindPage()
        {
            ViewModel.Tab.Subscribe(tab =>
            {
                UIUtil.SetTabSelected(invitationsTab, tab == GroupInboxTab.Invitations);
                UIUtil.SetTabSelected(requestsTab, tab == GroupInboxTab.JoinRequests);
                Render();
            }).AddTo(this);
            ViewModel.Invitations.Items.Subscribe(_ => RenderIf(GroupInboxTab.Invitations)).AddTo(this);
            ViewModel.JoinRequests.Items.Subscribe(_ => RenderIf(GroupInboxTab.JoinRequests)).AddTo(this);
            ViewModel.Invitations.IsLoadingMore.Subscribe(_ => UpdateLoadingMore()).AddTo(this);
            ViewModel.JoinRequests.IsLoadingMore.Subscribe(_ => UpdateLoadingMore()).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                invitationsTab.interactable = !busy;
                requestsTab.interactable = !busy;
                list.RefreshVisible();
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

        private void RenderIf(GroupInboxTab tab)
        {
            if (ViewModel.Tab.CurrentValue == tab)
                Render();
        }

        private void Render()
        {
            if (!_bound)
                return;
            if (ViewModel.Tab.CurrentValue == GroupInboxTab.Invitations)
                RenderInvitations();
            else
                RenderJoinRequests();
            UpdateLoadingMore();
        }

        private void UpdateLoadingMore() => list.SetLoadingMore(ViewModel.Tab.CurrentValue == GroupInboxTab.Invitations
            ? ViewModel.Invitations.IsLoadingMore.CurrentValue
            : ViewModel.JoinRequests.IsLoadingMore.CurrentValue);

        private void RenderInvitations()
        {
            emptyLabel.text = "No pending group invitations.";
            SetEmpty(emptyLabel, ViewModel.Invitations.Items.CurrentValue.Count == 0);
            list.Present(invitationRowPrefab, ViewModel.Invitations, (row, invitation) =>
            {
                row.BeginBind();
                row.SetContent(invitation.GroupName,
                    $"{UIUtil.EscapeRichText(invitation.GroupName)}  <size=75%><b><color=#FFBD74>as {invitation.Role}</color></b></size>",
                    $"from {UIUtil.EscapeRichText(invitation.InviterName)} · {Date(invitation.CreatedAt)}{Quote(invitation.Message)}");
                row.WithdrawButton.gameObject.SetActive(false);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.ViewButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(invitation.GroupId))
                    .AddTo(row.Bindings);
                row.AcceptButton.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptAsync(invitation).Forget())
                    .AddTo(row.Bindings);
                row.DeclineButton.OnClickAsObservable().Subscribe(_ => ViewModel.RejectAsync(invitation).Forget())
                    .AddTo(row.Bindings);
            });
        }

        private void RenderJoinRequests()
        {
            emptyLabel.text = "You have no pending join requests.";
            SetEmpty(emptyLabel, ViewModel.JoinRequests.Items.CurrentValue.Count == 0);
            list.Present(joinRequestRowPrefab, ViewModel.JoinRequests, (row, request) =>
            {
                row.BeginBind();
                row.SetContent(request.GroupName, UIUtil.EscapeRichText(request.GroupName),
                    $"sent {Date(request.CreatedAt)}{Quote(request.Message)}");
                row.AcceptButton.gameObject.SetActive(false);
                row.RejectButton.gameObject.SetActive(false);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.ViewButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(request.GroupId))
                    .AddTo(row.Bindings);
                row.CancelButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelAsync(request).Forget())
                    .AddTo(row.Bindings);
            });
        }

        private static string Date(long unixMs) =>
            DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime.ToString("g");

        private static string Quote(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : $"\n<i>“{UIUtil.EscapeRichText(message)}”</i>";
    }
}
