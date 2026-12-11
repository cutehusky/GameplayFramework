using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // Prefab page (Prefabs/Pages/ChatsPage); opened from the home page with UIManager.ShowPage<ChatsPage>().
    public class ChatsPage : BackendPage<ChatsPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private ChatRoomRow rowPrefab;

        private bool _wasOnTop = true;

        protected override void BindPage()
        {
            ViewModel.Rooms.Items.Subscribe(_ => Render()).AddTo(this);
            ViewModel.Rooms.IsLoadingMore.Subscribe(list.SetLoadingMore).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                list.RefreshVisible();
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
        }

        // Pages under the top one stay enabled, so reload when a chat opened from here is closed: its last
        // message and order have likely changed.
        private void LateUpdate()
        {
            var onTop = UIManager.Instance.GetTopPage() == gameObject;
            if (onTop && !_wasOnTop)
                ViewModel.RefreshAsync().Forget();
            _wasOnTop = onTop;
        }

        private void Render()
        {
            SetEmpty(emptyLabel, ViewModel.Rooms.Items.CurrentValue.Count == 0);
            list.Present(rowPrefab, ViewModel.Rooms, (row, room) =>
            {
                row.BeginBind();
                var name = string.IsNullOrEmpty(room.Name) ? (room.IsDirect ? "Direct chat" : "Group chat") : room.Name;
                var kind = room.IsDirect ? string.Empty : "  <size=80%><alpha=#88>GROUP</size>";
                row.SetContent(name, UIUtil.EscapeRichText(name) + kind, ChatsPageViewModel.Preview(room));
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
                if (row.OpenButton != null)
                    row.OpenButton.onClick.AddListener(() => ViewModel.OpenRoom(room));
                row.OnAvatarClick(() =>
                {
                    if (room.IsDirect && !string.IsNullOrEmpty(room.PeerId))
                        ViewModel.OpenProfile(room.PeerId);
                    else
                        ViewModel.OpenRoom(room);
                });
            });
        }
    }
}
