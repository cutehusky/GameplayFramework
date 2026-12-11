using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // Prefab page (Prefabs/Pages/ChatRoomPage); opened with ChatRoomPage.Show(roomId).
    // The list is flipped vertically in the prefab (scale y -1), so its first item, the newest message, sits at
    // the bottom and scrolling up loads older ones; each row is flipped back when it is bound.
    public class ChatRoomPage : BackendPage<ChatRoomPageViewModel>
    {
        private static readonly Vector3 FlippedRow = new(1f, -1f, 1f);

        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text titleLabel;
        [Tooltip("Optional: \"Direct chat\" / \"Group chat\".")]
        [SerializeField] private TMP_Text subtitleLabel;
        [Tooltip("Optional: opens the other player's profile or the group.")]
        [SerializeField] private Button peerButton;
        [SerializeField] private Button refreshButton;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private ChatMessageRow rowPrefab;

        [Header("Composer")]
        [SerializeField] private TMP_InputField messageInput;
        [SerializeField] private Button sendButton;
        [Tooltip("Optional: shown while editing a message.")]
        [SerializeField] private Button cancelEditButton;

        [Header("Updates")]
        [Tooltip("Seconds between checks for new messages while this page is on top.")]
        [SerializeField, Min(1f)] private float pollSeconds = 4f;

        private float _nextPoll;

        public static ChatRoomPage Show(string roomId)
        {
            var page = UIManager.Instance.ShowPage<ChatRoomPage>();
            page.ViewModel.Open(roomId);
            return page;
        }

        protected override void BindPage()
        {
            messageInput.characterLimit = ChatApi.MessageMaxLength;
            messageInput.BindTo(ViewModel.Draft, this);

            ViewModel.Room.Subscribe(room =>
            {
                titleLabel.text = room == null ? "Chat" : UIUtil.EscapeRichText(room.Name);
                if (subtitleLabel != null)
                    subtitleLabel.text = room == null ? "Loading…"
                        : !room.Active ? "You can't send messages in this chat."
                        : room.IsDirect ? "Direct chat" : "Group chat";
                if (peerButton != null)
                    peerButton.gameObject.SetActive(room != null);
                UpdateComposer();
                list.RefreshVisible();
            }).AddTo(this);
            ViewModel.Editing.Subscribe(editing =>
            {
                sendButton.SetText(editing == null ? "Send" : "Save");
                if (cancelEditButton != null)
                    cancelEditButton.gameObject.SetActive(editing != null);
                if (editing != null)
                    messageInput.ActivateInputField();
            }).AddTo(this);
            ViewModel.IsSending.CombineLatest(ViewModel.IsBusy, ViewModel.Draft, (_, _, _) => Unit.Default)
                .Subscribe(_ => UpdateComposer()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                list.RefreshVisible();
            }).AddTo(this);

            ViewModel.Messages.Items.Subscribe(_ => Render()).AddTo(this);
            ViewModel.Messages.IsLoadingMore.Subscribe(list.SetLoadingMore).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            if (peerButton != null)
                peerButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenPeer()).AddTo(this);
            sendButton.OnClickAsObservable().Subscribe(_ => Send()).AddTo(this);
            if (cancelEditButton != null)
                cancelEditButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelEdit()).AddTo(this);
            messageInput.onSubmit.AddListener(_ => Send());
        }

        private void Send()
        {
            ViewModel.SendAsync().Forget();
            messageInput.ActivateInputField();
        }

        private void UpdateComposer()
        {
            var canSend = ViewModel.CanSend;
            messageInput.interactable = canSend;
            if (messageInput.placeholder is TMP_Text placeholder)
                placeholder.text = canSend || ViewModel.Room.CurrentValue == null
                    ? "Write a message…"
                    : "You can't send messages in this chat.";
            sendButton.interactable = canSend && !ViewModel.IsSending.CurrentValue && !ViewModel.IsBusy.CurrentValue
                                      && !string.IsNullOrWhiteSpace(ViewModel.Draft.Value);
        }

        // No push from the backend: check for new messages now and then while the chat is on screen.
        private void Update()
        {
            if (Time.unscaledTime < _nextPoll)
                return;
            _nextPoll = Time.unscaledTime + pollSeconds;
            if (UIManager.Instance.GetTopPage() == gameObject)
                ViewModel.PollAsync().Forget();
        }

        private void Render()
        {
            SetEmpty(emptyLabel, ViewModel.Messages.Items.CurrentValue.Count == 0);
            list.Present(rowPrefab, ViewModel.Messages, (row, message) =>
            {
                row.BeginBind();
                row.transform.localScale = FlippedRow;
                var mine = ChatRoomPageViewModel.IsMine(message);
                var sender = mine ? "You"
                    : string.IsNullOrEmpty(message.SenderName) ? (message.Type == "system" ? "System" : "Player")
                    : message.SenderName;
                var time = ChatsPageViewModel.FormatTime(message.SentAt);
                var edited = message.EditedAt != null && !message.Deleted ? " · edited" : string.Empty;
                var title = $"<b>{UIUtil.EscapeRichText(sender)}</b>  <size=80%><alpha=#88>{time}{edited}</size>";
                var body = message.Deleted ? "<i><alpha=#88>Message deleted</i>" : UIUtil.EscapeRichText(message.Content);
                row.SetContent(sender, title, body);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                if (!string.IsNullOrEmpty(message.SenderId) && !mine)
                    row.OnAvatarClick(() => ViewModel.OpenProfile(message.SenderId));
                var canChange = mine && !message.Deleted && ViewModel.CanSend;
                if (row.EditButton != null)
                {
                    row.EditButton.gameObject.SetActive(canChange);
                    row.EditButton.onClick.AddListener(() => ViewModel.BeginEdit(message));
                }
                if (row.DeleteButton != null)
                {
                    row.DeleteButton.gameObject.SetActive(canChange);
                    // A reused row may still show the confirmation text of the item it showed before.
                    row.DeleteButton.SetText("Delete");
                    UIUtil.OnConfirmedClick(row.DeleteButton, () => ViewModel.DeleteAsync(message).Forget(), row,
                        "Tap again");
                }
            });
        }
    }
}
