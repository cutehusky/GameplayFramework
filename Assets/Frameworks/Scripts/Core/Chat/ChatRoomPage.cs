using System;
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
        private ReportMessageDialog _reportDialog;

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

        public static ChatRoomPage Show(string roomId)
        {
            var page = UIManager.Instance.ShowPage<ChatRoomPage>();
            page.ViewModel.Open(roomId);
            return page;
        }

        protected override void BindPage()
        {
            _reportDialog = new ReportMessageDialog(transform, messageInput, sendButton, backButton, ViewModel);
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
            var composer = messageInput.transform.parent;
            var preview = ChatMessageRow.CreatePreview(composer.parent, titleLabel);
            preview.transform.SetSiblingIndex(composer.GetSiblingIndex());
            ViewModel.PreviewUpdates.Subscribe(_ => list.RefreshVisible()).AddTo(this);
            ViewModel.Replying.Subscribe(reply =>
            {
                preview.gameObject.SetActive(reply != null);
                preview.text = reply == null ? "" : "Replying to " + ChatRoomPageViewModel.PreviewText(reply);
                if (reply != null)
                    messageInput.ActivateInputField();
            }).AddTo(this);
            ViewModel.Editing.CombineLatest(ViewModel.Replying, (edit, reply) => edit != null || reply != null)
                .Subscribe(active =>
                {
                    if (cancelEditButton != null)
                        cancelEditButton.gameObject.SetActive(active);
                }).AddTo(this);
            ViewModel.Editing.Subscribe(editing =>
            {
                sendButton.SetText(editing == null ? "Send" : "Save");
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

        private void Render()
        {
            var messages = ViewModel.Messages;
            var items = messages.Items.CurrentValue;
            SetEmpty(emptyLabel, items.Count == 0);
            list.Present(messages, messages.Version, rowPrefab, items.Count, (instance, index) =>
            {
                if (index >= items.Count)
                    return;
                var row = instance.GetComponent<ChatMessageRow>();
                var message = items[index];
                row.BeginBind();
                row.transform.localScale = FlippedRow;
                // Newest first, so the next index is the message immediately above this one.
                var day = DateTimeOffset.FromUnixTimeMilliseconds(message.SentAt).LocalDateTime.Date;
                var startsDay = index + 1 == items.Count ||
                    DateTimeOffset.FromUnixTimeMilliseconds(items[index + 1].SentAt).LocalDateTime.Date != day;
                row.SetDateDivider(startsDay ? day : null);
                var mine = ChatRoomPageViewModel.IsMine(message);
                var sender = mine ? "You"
                    : string.IsNullOrEmpty(message.SenderName) ? (message.Type == "system" ? "System" : "Player")
                    : message.SenderName;
                var time = ChatsPageViewModel.FormatTime(message.SentAt);
                var edited = message.EditedAt != null && !message.Deleted ? " · edited" : string.Empty;
                var title = $"<b>{UIUtil.EscapeRichText(sender)}</b>  <size=75%><color=#A5A9B2>{time}{edited}</color></size>";
                var body = message.Deleted ? "<i><alpha=#88>Message deleted</i>" : UIUtil.EscapeRichText(message.Content);
                row.SetContent(sender, title, body);
                row.SetReplyPreview(message.Deleted || string.IsNullOrEmpty(message.ReplyToMsgId)
                    ? null : ViewModel.ReplyPreview(message.ReplyToMsgId));
                row.SetReactions(message.Deleted ? null : ViewModel.ReactionsFor(message.Id),
                    ViewModel.CanSend ? (emoji, add) => ViewModel.ChangeReactionAsync(message.Id, emoji, add).Forget() : null);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                if (!string.IsNullOrEmpty(message.SenderId) && !mine)
                    row.OnAvatarClick(() => ViewModel.OpenProfile(message.SenderId));
                var canChange = mine && !message.Deleted && ViewModel.CanSend;
                row.SetSender(mine, message.Deleted ? null : message.Content,
                    !mine && !string.IsNullOrEmpty(message.SenderId) ? () => ViewModel.OpenProfile(message.SenderId) : null,
                    !message.Deleted && ViewModel.CanSend ? () => ViewModel.BeginReply(message) : null,
                    canChange ? () => ViewModel.BeginEdit(message) : null,
                    canChange ? () => ViewModel.DeleteAsync(message).Forget() : null,
                    !mine && !message.Deleted && message.Type == "user" && !string.IsNullOrEmpty(message.SenderId)
                        ? () => _reportDialog.Open(message) : null);
            });
        }
    }
}
