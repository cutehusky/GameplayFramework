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
    // Built in code; opened with UIManager.ShowPage<FriendRequestsPage>().
    public class FriendRequestsPage : UIViewPage<FriendRequestsPageViewModel>
    {
        private readonly List<Selectable> _rowButtons = new();
        private RectTransform _list;
        private TMP_Text _emptyLabel;

        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject);

            var header = UIBuilder.Row(root, 56);
            var backButton = UIBuilder.Button(header, "Back", 120, color: UIBuilder.SecondaryColor);
            UIBuilder.Label(header, "Friend requests", 36, FontStyles.Bold, flexible: true);
            var refreshButton = UIBuilder.Button(header, "Refresh", 140, color: UIBuilder.SecondaryColor);

            var tabs = UIBuilder.Row(root, 48);
            var receivedTab = UIBuilder.Button(tabs, "Received", 180);
            var sentTab = UIBuilder.Button(tabs, "Sent", 180);

            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            _list = UIBuilder.ScrollList(root);
            _emptyLabel = UIBuilder.Label(_list, string.Empty, 20, color: UIBuilder.MutedTextColor);

            ViewModel.Direction.Subscribe(direction =>
            {
                var received = direction == FriendRequestDirection.Received;
                receivedTab.GetComponent<Image>().color = received ? UIBuilder.ButtonColor : UIBuilder.SecondaryColor;
                sentTab.GetComponent<Image>().color = received ? UIBuilder.SecondaryColor : UIBuilder.ButtonColor;
                _emptyLabel.text = received ? "No pending requests." : "You have no pending sent requests.";
            }).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);
            ViewModel.Requests.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                receivedTab.interactable = !busy;
                sentTab.interactable = !busy;
                foreach (var button in _rowButtons)
                    button.interactable = !busy;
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
            _rowButtons.Clear();
            for (var i = _list.childCount - 1; i >= 0; i--)
            {
                var child = _list.GetChild(i).gameObject;
                if (child != _emptyLabel.gameObject)
                    Destroy(child);
            }
            _emptyLabel.gameObject.SetActive(requests.Count == 0);

            var received = ViewModel.Direction.CurrentValue == FriendRequestDirection.Received;
            foreach (var request in requests)
            {
                var hasMessage = !string.IsNullOrEmpty(request.Message);
                var row = UIBuilder.Row(_list, hasMessage ? 104 : 72, background: UIBuilder.RowColor, padding: 16);
                var label = UIBuilder.Label(row, string.Empty, 22, flexible: true);
                label.richText = true;
                var sent = DateTimeOffset.FromUnixTimeMilliseconds(request.CreatedAt).LocalDateTime;
                label.text = $"{(received ? "From" : "To")} {UIBuilder.EscapeRichText(ViewModel.OtherName(request))}\n" +
                             $"<size=70%><color=#A6ABB8>{ViewModel.OtherId(request)} · {sent:g}</color></size>" +
                             (hasMessage
                                 ? $"\n<size=75%><i>\u201C{UIBuilder.EscapeRichText(request.Message)}\u201D</i></size>"
                                 : string.Empty);
                UIBuilder.Size(label, height: hasMessage ? 88 : 56, flexibleWidth: 1);

                var item = request;
                if (received)
                {
                    var accept = UIBuilder.Button(row, "Accept", 120, 44);
                    var reject = UIBuilder.Button(row, "Reject", 120, 44, UIBuilder.SecondaryColor);
                    AddRowButton(accept);
                    AddRowButton(reject);
                    accept.OnClickAsObservable().Subscribe(_ => ViewModel.AcceptAsync(item).Forget()).AddTo(row);
                    reject.OnClickAsObservable().Subscribe(_ => ViewModel.RejectAsync(item).Forget()).AddTo(row);
                }
                else
                {
                    var cancel = UIBuilder.Button(row, "Cancel", 120, 44, UIBuilder.SecondaryColor);
                    AddRowButton(cancel);
                    cancel.OnClickAsObservable().Subscribe(_ => ViewModel.CancelAsync(item).Forget()).AddTo(row);
                }
            }
        }

        private void AddRowButton(Selectable button)
        {
            button.interactable = !ViewModel.IsBusy.CurrentValue;
            _rowButtons.Add(button);
        }
    }
}
