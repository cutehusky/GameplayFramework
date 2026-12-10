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
    // Prefab page (Prefabs/Pages/FriendRequestsPage); opened with UIManager.ShowPage<FriendRequestsPage>().
    public class FriendRequestsPage : UIViewPage<FriendRequestsPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("Tabs")]
        [SerializeField] private Button receivedTab;
        [SerializeField] private Button sentTab;

        [Header("List")]
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private FriendRequestRow rowPrefab;

        private readonly List<ListRow> _rows = new();

        protected override void Bind()
        {
            ViewModel.Direction.Subscribe(direction =>
            {
                var received = direction == FriendRequestDirection.Received;
                UIUtil.SetTabSelected(receivedTab, received);
                UIUtil.SetTabSelected(sentTab, !received);
                emptyLabel.text = received ? "No pending requests." : "You have no pending sent requests.";
            }).AddTo(this);
            statusLabel.BindStatus(ViewModel.Status, this);
            ViewModel.Requests.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                receivedTab.interactable = !busy;
                sentTab.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            receivedTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowDirection(FriendRequestDirection.Received)).AddTo(this);
            sentTab.OnClickAsObservable()
                .Subscribe(_ => ViewModel.ShowDirection(FriendRequestDirection.Sent)).AddTo(this);
        }

        private void Render(IReadOnlyList<FriendRequestInfo> requests)
        {
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            emptyLabel.gameObject.SetActive(requests.Count == 0);

            var received = ViewModel.Direction.CurrentValue == FriendRequestDirection.Received;
            foreach (var request in requests)
            {
                var row = Instantiate(rowPrefab, listContent);
                var name = ViewModel.OtherName(request);
                var sent = DateTimeOffset.FromUnixTimeMilliseconds(request.CreatedAt).LocalDateTime;
                row.SetContent(name,
                    $"<size=75%><color=#9AA3B5>{(received ? "FROM" : "TO")}</color></size>  {UIUtil.EscapeRichText(name)}",
                    $"{ViewModel.OtherId(request)} · {sent:g}" +
                    (string.IsNullOrEmpty(request.Message)
                        ? string.Empty
                        : $"\n<i>“{UIUtil.EscapeRichText(request.Message)}”</i>"));
                row.AcceptButton.gameObject.SetActive(received);
                row.RejectButton.gameObject.SetActive(received);
                row.CancelButton.gameObject.SetActive(!received);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
                _rows.Add(row);

                var item = request;
                row.OnAvatarClick(() => ViewModel.OpenProfile(ViewModel.OtherId(item)));
                row.AcceptButton.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptAsync(item).Forget()).AddTo(row);
                row.RejectButton.OnClickAsObservable().Subscribe(_ => ViewModel.RejectAsync(item).Forget()).AddTo(row);
                row.CancelButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelAsync(item).Forget()).AddTo(row);
            }
        }
    }
}
