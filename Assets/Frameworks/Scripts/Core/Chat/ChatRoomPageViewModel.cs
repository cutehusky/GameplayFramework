using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.Utils;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Chat
{
    // One chat: its messages newest first (the page shows them bottom-up), page by page into the past, a
    // composer for sending and editing, and deleting the player's own messages.
    public class ChatRoomPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<ChatRoomInfo> _room = new(null);
        private readonly ReactiveProperty<ChatMessageInfo> _editing = new(null);
        private readonly ReactiveProperty<bool> _isSending = new(false);
        private readonly PagedList<ChatMessageInfo> _messages;
        private readonly Dictionary<string, ChatMessageInfo> _pendingLive = new(StringComparer.Ordinal);
        private string _roomId;
        private CancellationTokenSource _roomStream;
        private bool _ready;
        private bool _refreshNeeded;
        private bool _historyLoaded;
        private bool _readingSnapshot;
        private bool _syncing;
        private int _contiguousSeqId;
        private int _highestSeqId;

        public ReadOnlyReactiveProperty<ChatRoomInfo> Room => _room;

        // The own message being edited in the composer, or null when the composer sends a new message.
        public ReadOnlyReactiveProperty<ChatMessageInfo> Editing => _editing;

        public ReadOnlyReactiveProperty<bool> IsSending => _isSending;

        public ReactiveProperty<string> Draft { get; } = new(string.Empty);

        public PagedList<ChatMessageInfo> Messages => _messages;

        public ChatRoomPageViewModel()
        {
            _messages = new PagedList<ChatMessageInfo>((cursor, token) =>
                ChatApi.ListMessagesAsync(_roomId, cursor, cancellationToken: token), MergeChatMessages);
            Disposables.Add(_room);
            Disposables.Add(_editing);
            Disposables.Add(_isSending);
            Disposables.Add(Draft);
            Disposables.Add(_messages);
        }

        // Called right after the page is shown (ChatRoomPage.Show).
        public void Open(string roomId)
        {
            if (_roomStream != null && _roomId == roomId)
                return;
            _roomStream?.Cancel();
            _roomId = roomId;
            _room.Value = null;
            _editing.Value = null;
            _isSending.Value = false;
            Draft.Value = string.Empty;
            _messages.Clear();
            _pendingLive.Clear();
            _ready = _refreshNeeded = _historyLoaded = _readingSnapshot = _syncing = false;
            _contiguousSeqId = _highestSeqId = 0;
            _roomStream = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
            MaintainRoomAsync(roomId, _roomStream).Forget();
        }

        public UniTask RefreshAsync()
        {
            _refreshNeeded = true;
            return _roomStream is { } stream ? SynchronizeAsync(_roomId, stream.Token) : UniTask.CompletedTask;
        }

        private async UniTask MaintainRoomAsync(string roomId, CancellationTokenSource stream)
        {
            try
            {
                await UniTask.WhenAll(ListenLoopAsync(roomId, stream), RecoverLoopAsync(roomId, stream.Token));
            }
            catch (OperationCanceledException) when (stream.IsCancellationRequested) { }
            finally
            {
                stream.Cancel();
                if (ReferenceEquals(_roomStream, stream))
                {
                    _ready = false;
                    _roomStream = null;
                }
                stream.Dispose();
            }
        }

        public void LoadMore()
        {
            if (_historyLoaded && !_readingSnapshot && _messages.CanLoadMore && _roomStream is { } stream)
                LoadOlderAsync(stream.Token).Forget();
        }

        private async UniTask LoadOlderAsync(CancellationToken token)
        {
            await LoadMoreAsync(_messages);
            if (!token.IsCancellationRequested && !_readingSnapshot)
                FlushLiveMessages();
        }

        private async UniTask ListenLoopAsync(string roomId, CancellationTokenSource stream)
        {
            var token = stream.Token;
            while (!token.IsCancellationRequested)
            {
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
                connection.CancelAfter(TimeSpan.FromSeconds(45));
                try
                {
                    await ChatApi.ListenAsync(roomId, update =>
                    {
                        if (connection.IsCancellationRequested)
                            return;
                        connection.CancelAfter(TimeSpan.FromSeconds(45));
                        ReceiveUpdate(update, token);
                    }, connection.Token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (OperationCanceledException) when (connection.IsCancellationRequested) { }
                catch (RestApiException exception) when (exception.StatusCode is 401 or 403 or 404)
                {
                    if (!token.IsCancellationRequested)
                    {
                        _room.Value = null;
                        _messages.Clear();
                        CancelEdit();
                        ShowError(FriendApi.DescribeError(exception));
                        stream.Cancel();
                    }
                    return;
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"Chat stream disconnected: {exception.Message}");
                }
                if (token.IsCancellationRequested)
                    return;
                _ready = false;
                await UniTask.Delay(1500, ignoreTimeScale: true, cancellationToken: token);
            }
        }

        private void ReceiveUpdate(ChatRoomEventInfo update, CancellationToken token)
        {
            if (token.IsCancellationRequested || update == null)
                return;
            _highestSeqId = Math.Max(_highestSeqId, update.LastSeqId);
            if (update.Kind == "ready")
            {
                _ready = true;
                RefreshAsync().Forget();
                return;
            }
            if (update.Message is { } message)
                ApplyLiveMessage(message);

            // A heartbeat can reveal a missed message even when no subsequent message event arrives.
            if (update.Kind == "heartbeat" && _historyLoaded && _contiguousSeqId < _highestSeqId)
                SynchronizeAsync(_roomId, token).Forget();
        }

        private async UniTask RecoverLoopAsync(string roomId, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: token);
                await SynchronizeAsync(roomId, token);
            }
        }

        private async UniTask SynchronizeAsync(string roomId, CancellationToken token)
        {
            if (token.IsCancellationRequested || !_ready || _syncing)
                return;
            _syncing = true;
            try
            {
                if (_refreshNeeded)
                {
                    _refreshNeeded = false;
                    _readingSnapshot = true;
                    try
                    {
                        var room = await ChatApi.GetRoomAsync(roomId, token);
                        await _messages.ReloadAsync(token);
                        if (token.IsCancellationRequested)
                            return;
                        _room.Value = room;
                        var items = _messages.Items.CurrentValue;
                        if (!_historyLoaded && items.Count > 0)
                            _contiguousSeqId = Math.Max(0, items[items.Count - 1].SeqId - 1);
                        _historyLoaded = true;
                    }
                    catch
                    {
                        if (!token.IsCancellationRequested)
                            _refreshNeeded = true;
                        throw;
                    }
                    finally
                    {
                        if (!token.IsCancellationRequested)
                        {
                            _readingSnapshot = false;
                            if (_historyLoaded)
                                FlushLiveMessages();
                        }
                    }
                }

                if (_historyLoaded && _contiguousSeqId < _highestSeqId)
                {
                    var page = await ChatApi.CatchUpMessagesAsync(roomId, _contiguousSeqId, token);
                    if (!token.IsCancellationRequested)
                    {
                        _messages.MergeItems(page.Items);
                        AdvanceSequence();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception) { Debug.LogWarning($"Chat history sync failed: {exception.Message}"); }
            finally { if (!token.IsCancellationRequested) _syncing = false; }
        }

        private void ApplyLiveMessage(ChatMessageInfo message)
        {
            _highestSeqId = Math.Max(_highestSeqId, message.SeqId);
            if (!_historyLoaded || _readingSnapshot || _messages.IsLoadingMore.CurrentValue)
            {
                _pendingLive[message.Id] = _pendingLive.TryGetValue(message.Id, out var prior)
                    ? NewerMessage(prior, message) : message;
                return;
            }
            if (IsInWindow(message))
                _messages.MergeItems(new[] { message });
            AdvanceSequence();
        }

        private bool IsInWindow(ChatMessageInfo message)
        {
            var items = _messages.Items.CurrentValue;
            return message.SeqId > _contiguousSeqId ||
                (items.Count > 0 && message.SeqId >= items[items.Count - 1].SeqId);
        }

        private void FlushLiveMessages()
        {
            var live = _pendingLive.Values.Where(IsInWindow).ToList();
            _pendingLive.Clear();
            _messages.MergeItems(live);
            AdvanceSequence();
        }

        private void AdvanceSequence()
        {
            var items = _messages.Items.CurrentValue;
            for (var i = items.Count - 1; i >= 0; i--)
            {
                var seqId = items[i].SeqId;
                if (seqId > (long)_contiguousSeqId + 1)
                    break;
                _contiguousSeqId = Math.Max(_contiguousSeqId, seqId);
            }
        }

        private static IReadOnlyList<ChatMessageInfo> MergeChatMessages(IReadOnlyList<ChatMessageInfo> current,
            IReadOnlyList<ChatMessageInfo> incoming)
        {
            var byId = new Dictionary<string, ChatMessageInfo>(StringComparer.Ordinal);
            foreach (var message in current.Concat(incoming))
                byId[message.Id] = byId.TryGetValue(message.Id, out var prior) ? NewerMessage(prior, message) : message;
            return byId.Values.OrderByDescending(message => message.SeqId).ToList();
        }

        private static ChatMessageInfo NewerMessage(ChatMessageInfo current, ChatMessageInfo incoming)
        {
            if (current.Deleted != incoming.Deleted ? current.Deleted
                : (current.EditedAt ?? 0) != (incoming.EditedAt ?? 0) ? (current.EditedAt ?? 0) > (incoming.EditedAt ?? 0)
                : current.EditVersion > incoming.EditVersion)
                return current;
            incoming.SenderName ??= current.SenderName;
            return incoming;
        }

        public bool CanSend => _room.Value is { Active: true };

        public static bool IsMine(ChatMessageInfo message) =>
            message.SenderId != null && message.SenderId == AuthService.Instance.PlayerSession?.PlayerId;

        // Sends the draft, or saves it as the edited message's new text.
        public async UniTask SendAsync()
        {
            var text = Draft.Value?.Trim();
            if (string.IsNullOrEmpty(text) || _isSending.Value || !CanSend || _roomStream is not { } stream)
                return;
            var token = stream.Token;
            var roomId = _roomId;
            if (token.IsCancellationRequested)
                return;
            _isSending.Value = true;
            try
            {
                if (_editing.Value is { } editing)
                {
                    var updated = await ChatApi.EditMessageAsync(roomId, editing.Id, text, token);
                    if (token.IsCancellationRequested)
                        return;
                    var current = _messages.Items.CurrentValue.FirstOrDefault(m => m.Id == updated.Id);
                    if (current != null && !current.Deleted && (current.EditedAt ?? 0) < updated.EditedAt)
                    {
                        _messages.Replace(m => m.Id == updated.Id, new ChatMessageInfo
                        {
                            Id = current.Id, RoomId = current.RoomId, Type = current.Type,
                            SeqId = current.SeqId, EditVersion = current.EditVersion,
                            ContentType = current.ContentType, Content = text, SenderId = current.SenderId,
                            SenderName = current.SenderName, SentAt = current.SentAt, EditedAt = updated.EditedAt,
                        });
                    }
                    _editing.Value = null;
                }
                else
                {
                    var sender = AuthService.Instance.PlayerSession;
                    var sent = await ChatApi.SendMessageAsync(roomId, text, token);
                    if (token.IsCancellationRequested)
                        return;
                    ApplyLiveMessage(new ChatMessageInfo
                    {
                        Id = sent.Id,
                        RoomId = roomId,
                        SeqId = sent.SeqId,
                        Type = "user",
                        ContentType = "text",
                        Content = text,
                        SenderId = sender?.PlayerId,
                        SenderName = sender?.Name,
                        SentAt = sent.SentAt,
                    });
                }
                Draft.Value = string.Empty;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception);
                ShowError(FriendApi.DescribeError(exception));
            }
            finally
            {
                if (!token.IsCancellationRequested)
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
            if (!IsMine(message) || message.Deleted || _roomStream is not { } stream)
                return;
            var roomId = _roomId;
            var token = stream.Token;
            if (!await RunAsync(_ => ChatApi.DeleteMessageAsync(roomId, message.Id, token)) || token.IsCancellationRequested)
                return;
            if (_editing.Value?.Id == message.Id)
                CancelEdit();
            _messages.Replace(m => m.Id == message.Id, new ChatMessageInfo
            {
                Id = message.Id, RoomId = message.RoomId, Type = message.Type, ContentType = message.ContentType,
                SeqId = message.SeqId, EditVersion = message.EditVersion,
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
