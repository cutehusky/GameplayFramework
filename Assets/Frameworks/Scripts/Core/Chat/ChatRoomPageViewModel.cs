using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Chat
{
    // One chat: its messages newest first (the page shows them bottom-up), page by page into the past, a
    // composer for sending and editing, and deleting the player's own messages. The backend has no push, so
    // the page polls (PollAsync) for new messages while it is on top.
    public class ChatRoomPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<ChatRoomInfo> _room = new(null);
        private readonly ReactiveProperty<ChatMessageInfo> _editing = new(null);
        private readonly ReactiveProperty<bool> _isSending = new(false);
        private readonly PagedList<ChatMessageInfo> _messages;
        private string _roomId;
        private bool _polling;

        public ReadOnlyReactiveProperty<ChatRoomInfo> Room => _room;

        // The own message being edited in the composer, or null when the composer sends a new message.
        public ReadOnlyReactiveProperty<ChatMessageInfo> Editing => _editing;

        public ReadOnlyReactiveProperty<bool> IsSending => _isSending;

        public ReactiveProperty<string> Draft { get; } = new(string.Empty);

        public PagedList<ChatMessageInfo> Messages => _messages;

        public ChatRoomPageViewModel()
        {
            _messages = new PagedList<ChatMessageInfo>((cursor, token) =>
                ChatApi.ListMessagesAsync(_roomId, cursor, cancellationToken: token));
            Disposables.Add(_room);
            Disposables.Add(_editing);
            Disposables.Add(_isSending);
            Disposables.Add(Draft);
            Disposables.Add(_messages);
        }

        // Called right after the page is shown (ChatRoomPage.Show).
        public void Open(string roomId)
        {
            _roomId = roomId;
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            if (string.IsNullOrEmpty(_roomId))
                return;
            await LoadAsync(async token =>
            {
                _room.Value = await ChatApi.GetRoomAsync(_roomId, token);
                await _messages.ReloadAsync(token);
            });
        }

        public void LoadMore()
        {
            if (_messages.CanLoadMore)
                LoadMoreAsync(_messages).Forget();
        }

        // Fetches the newest messages and merges them in (new ones, edits, deletions) without disturbing the
        // page. Quiet: no indicator, and failures only go to the log (the next poll tries again).
        public async UniTask PollAsync()
        {
            if (_polling || IsBusy.CurrentValue || _room.Value == null || Lifetime.IsCancellationRequested)
                return;
            _polling = true;
            try
            {
                var page = await ChatApi.ListMessagesAsync(_roomId, cancellationToken: Lifetime);
                if (Lifetime.IsCancellationRequested || IsBusy.CurrentValue)
                    return;
                if (!_messages.MergeFirstPage(page.Items, m => m.Id) && page.Items.Count > 0)
                    await LoadAsync(token => _messages.ReloadAsync(token));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Chat poll failed: {exception.Message}");
            }
            finally
            {
                _polling = false;
            }
        }

        public bool CanSend => _room.Value is { Active: true };

        public static bool IsMine(ChatMessageInfo message) =>
            message.SenderId != null && message.SenderId == AuthService.Instance.PlayerSession?.PlayerId;

        // Sends the draft, or saves it as the edited message's new text.
        public async UniTask SendAsync()
        {
            var text = Draft.Value?.Trim();
            if (string.IsNullOrEmpty(text) || _isSending.Value || !CanSend || Lifetime.IsCancellationRequested)
                return;
            _isSending.Value = true;
            try
            {
                if (_editing.Value is { } editing)
                {
                    var updated = await ChatApi.EditMessageAsync(_roomId, editing.Id, text, Lifetime);
                    var current = _messages.Items.CurrentValue.FirstOrDefault(m => m.Id == updated.Id);
                    if (current != null && !current.Deleted && (current.EditedAt ?? 0) <= updated.EditedAt)
                    {
                        _messages.Replace(m => m.Id == updated.Id, new ChatMessageInfo
                        {
                            Id = current.Id, RoomId = current.RoomId, Type = current.Type,
                            ContentType = current.ContentType, Content = text, SenderId = current.SenderId,
                            SenderName = current.SenderName, SentAt = current.SentAt, EditedAt = updated.EditedAt,
                        });
                    }
                    _editing.Value = null;
                }
                else
                {
                    var sent = await ChatApi.SendMessageAsync(_roomId, text, Lifetime);
                    if (!_messages.MergeFirstPage(new[] { sent }, m => m.Id))
                        await _messages.ReloadAsync(Lifetime);
                }
                Draft.Value = string.Empty;
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception);
                ShowError(FriendApi.DescribeError(exception));
            }
            finally
            {
                if (!Lifetime.IsCancellationRequested)
                    _isSending.Value = false;
            }
        }

        public void BeginEdit(ChatMessageInfo message)
        {
            if (!IsMine(message) || message.Deleted)
                return;
            _editing.Value = message;
            Draft.Value = message.Content ?? string.Empty;
        }

        public void CancelEdit()
        {
            if (_editing.Value == null)
                return;
            _editing.Value = null;
            Draft.Value = string.Empty;
        }

        public async UniTask DeleteAsync(ChatMessageInfo message)
        {
            if (!IsMine(message) || message.Deleted)
                return;
            if (!await RunAsync(token => ChatApi.DeleteMessageAsync(_roomId, message.Id, token)))
                return;
            if (_editing.Value?.Id == message.Id)
                CancelEdit();
            _messages.Replace(m => m.Id == message.Id, new ChatMessageInfo
            {
                Id = message.Id, RoomId = message.RoomId, Type = message.Type, ContentType = message.ContentType,
                SenderId = message.SenderId, SenderName = message.SenderName, SentAt = message.SentAt,
                EditedAt = message.EditedAt, Deleted = true,
            });
        }

        // Opens the other player's profile (direct chats) or the group (group chats).
        public void OpenPeer()
        {
            var room = _room.Value;
            if (room == null)
                return;
            if (room.IsDirect && !string.IsNullOrEmpty(room.PeerId))
                OpenProfile(room.PeerId);
            else if (!string.IsNullOrEmpty(room.GroupId))
                UIManager.Instance.ShowPage<GroupDetailPage>().Open(room.GroupId);
        }
    }
}
