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
        private readonly ReactiveProperty<ChatMessageInfo> _replying = new(null);
        private readonly Dictionary<string, ChatMessageInfo> _previews = new();
        private readonly HashSet<string> _loadingPreviews = new();
        private readonly Dictionary<string, PlayerReaction[]> _reactions = new();
        private readonly HashSet<string> _reactionQueue = new();
        private bool _fetchingReactions;
        private long _lastReactionMutationSeqId;
        private long _lastMessageMutationSeqId;
        private long _highestMessageMutationSeqId;
        private readonly Subject<Unit> _previewUpdates = new();
        public Observable<Unit> PreviewUpdates => _previewUpdates;
        public ReadOnlyReactiveProperty<ChatMessageInfo> Replying => _replying;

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
            Disposables.Add(_replying);
            Disposables.Add(_previewUpdates);
            _messages.Items.Subscribe(IndexMessages).AddTo(Disposables);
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
            _lastReactionMutationSeqId = 0;
            _lastMessageMutationSeqId = _highestMessageMutationSeqId = 0;
            _previews.Clear();
            _loadingPreviews.Clear();
            _reactions.Clear();
            _reactionQueue.Clear();
            _fetchingReactions = false;
            _replying.Value = null;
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
                        Debug.LogWarning($"Chat stream failed: {exception.RequestMethod} {exception.RequestUrl} " +
                                         $"returned HTTP {exception.StatusCode} ({exception.Message})");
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
            if (update.LastMessageMutationSeqId is { } mutation)
                _highestMessageMutationSeqId = Math.Max(_highestMessageMutationSeqId, mutation);
            if (update.Kind == "ready")
            {
                _ready = true;
                if (!_historyLoaded)
                {
                    // The first snapshot already includes mutations committed before the subscription.
                    _lastMessageMutationSeqId = _highestMessageMutationSeqId;
                    _lastReactionMutationSeqId = update.LastReactionMutationSeqId ?? 0;
                    RefreshAsync().Forget();
                    return;
                }
                if (update.LastMessageMutationSeqId == null || update.LastReactionMutationSeqId == null)
                {
                    // A server from before mutation tracking requires a fresh snapshot.
                    _reactions.Clear();
                    RefreshAsync().Forget();
                    return;
                }
            }
            if (update.LastReactionMutationSeqId is { } latest && latest > _lastReactionMutationSeqId)
            {
                _lastReactionMutationSeqId = latest;
                RefreshLoadedReactions();
            }
            else if (update.Kind == "heartbeat")
            {
                // A failed lookup leaves no cache entry. Retry those IDs even with an unchanged sequence.
                foreach (var item in _messages.Items.CurrentValue)
                    if (!item.Deleted && _reactions.TryAdd(item.Id, null))
                        QueueReactions(item.Id);
            }
            if (update.Kind is "reaction_set" or "reaction_unset")
            {
                if (update.ReactionSeqId is { } seq)
                {
                    if (seq <= _lastReactionMutationSeqId)
                        return;
                    var missed = seq > _lastReactionMutationSeqId + 1;
                    _lastReactionMutationSeqId = seq;
                    if (missed)
                    {
                        RefreshLoadedReactions();
                        return;
                    }
                }
                if (update.MessageId != null && _messages.Items.CurrentValue.Any(m => m.Id == update.MessageId && !m.Deleted))
                {
                    _reactions.TryAdd(update.MessageId, null);
                    QueueReactions(update.MessageId);
                }
                else if (update.MessageId != null)
                    _reactions.Remove(update.MessageId);
                return;
            }
            if (update.Message is { } message)
            {
                ApplyLiveMessage(message);
                _highestMessageMutationSeqId = Math.Max(_highestMessageMutationSeqId, message.MutationSeqId);
                if (message.MutationSeqId == _lastMessageMutationSeqId + 1)
                    _lastMessageMutationSeqId = message.MutationSeqId;
            }

            if (_historyLoaded && (_lastMessageMutationSeqId < _highestMessageMutationSeqId ||
                                   _contiguousSeqId < _highestSeqId))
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
                        token.ThrowIfCancellationRequested();
                        _previews.Clear();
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

                if (_historyLoaded && _lastMessageMutationSeqId < _highestMessageMutationSeqId &&
                    !_messages.IsLoadingMore.CurrentValue)
                {
                    var through = _highestMessageMutationSeqId;
                    await RefreshMessageMutationsAsync(roomId, token);
                    token.ThrowIfCancellationRequested();
                    _lastMessageMutationSeqId = Math.Max(_lastMessageMutationSeqId, through);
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

        // Reconcile loaded pages and quoted originals without resetting the history cursor or reactions.
        private async UniTask RefreshMessageMutationsAsync(string roomId, CancellationToken token)
        {
            var items = _messages.Items.CurrentValue;
            var loaded = new HashSet<string>(items.Select(m => m.Id));
            var ids = new HashSet<string>(loaded);
            foreach (var item in items)
                if (!item.Deleted && !string.IsNullOrEmpty(item.ReplyToMsgId))
                    ids.Add(item.ReplyToMsgId);

            var pending = ids.ToList();
            var changes = new List<ChatMessageInfo>();
            for (var i = 0; i < pending.Count; i += 100)
            {
                var batch = pending.GetRange(i, Math.Min(100, pending.Count - i)).ToArray();
                var results = await ChatApi.GetMessagesAsync(roomId, batch, token);
                token.ThrowIfCancellationRequested();
                foreach (var message in results)
                {
                    var latest = _previews.TryGetValue(message.Id, out var prior) && prior != null
                        ? NewerMessage(prior, message) : message;
                    _previews[message.Id] = latest;
                    if (loaded.Contains(message.Id))
                        changes.Add(latest);
                    if (_replying.Value?.Id == message.Id)
                        _replying.Value = latest.Deleted ? null : latest;
                    if (latest.Deleted && _editing.Value?.Id == message.Id)
                        CancelEdit();
                }
            }
            _messages.MergeItems(changes);
            _previewUpdates.OnNext(Unit.Default);
        }

        // Keep lookup results separate from paged history and its sequence cursor.
        private void IndexMessages(IReadOnlyList<ChatMessageInfo> items)
        {
            if (_roomStream == null || _roomStream.IsCancellationRequested)
                return;
            foreach (var item in items)
            {
                _previews[item.Id] = item;
                if (item.Deleted)
                    _reactions.Remove(item.Id);
                else if (_reactions.TryAdd(item.Id, null))
                    QueueReactions(item.Id);
            }

            var missing = new List<string>();
            foreach (var item in items)
            {
                var id = item.ReplyToMsgId;
                if (!item.Deleted && !string.IsNullOrEmpty(id) && !_previews.ContainsKey(id) && _loadingPreviews.Add(id))
                    missing.Add(id);
            }
            for (var i = 0; i < missing.Count; i += 100)
                LoadPreviewsAsync(missing.GetRange(i, Math.Min(100, missing.Count - i)).ToArray(), _roomStream.Token).Forget();
        }

        public PlayerReaction[] ReactionsFor(string id) =>
            _reactions.TryGetValue(id, out var entries) ? entries : null;

        public static bool IsMyReaction(PlayerReaction entry) =>
            entry.PlayerId == AuthService.Instance.PlayerSession?.PlayerId;

        public async UniTask ChangeReactionAsync(string id, string reaction, bool add)
        {
            if (!CanSend || ReactionsFor(id) == null || _roomStream is not { } stream)
                return;
            var token = stream.Token;
            try
            {
                if (add)
                    await ChatApi.AddReactionAsync(_roomId, id, reaction, token);
                else
                    await ChatApi.RemoveReactionAsync(_roomId, id, reaction, token);
                if (!token.IsCancellationRequested)
                    QueueReactions(id);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { ShowError(FriendApi.DescribeError(e)); }
        }

        private void RefreshLoadedReactions()
        {
            // Drop old pages too, so loading them again cannot reuse stale counts.
            _reactions.Clear();
            _reactionQueue.Clear();
            foreach (var item in _messages.Items.CurrentValue)
                if (!item.Deleted && _reactions.TryAdd(item.Id, null))
                    QueueReactions(item.Id);
        }

        private void QueueReactions(string id)
        {
            if (_roomStream == null || _roomStream.IsCancellationRequested)
                return;
            _reactionQueue.Add(id);
            if (!_fetchingReactions)
                FetchReactionsAsync(_roomStream.Token).Forget();
        }

        private async UniTask FetchReactionsAsync(CancellationToken token)
        {
            _fetchingReactions = true;
            try
            {
                while (_reactionQueue.Count > 0)
                {
                    // Coalesce page loads and bursts of events. A change during the request queues a fresh read.
                    await UniTask.NextFrame(cancellationToken: token);
                    var ids = _reactionQueue.Take(100).ToArray();
                    _reactionQueue.ExceptWith(ids);
                    MessageReactions[] groups;
                    try
                    {
                        groups = await ChatApi.GetReactionsAsync(_roomId, ids, token);
                    }
                    catch (Exception e) when (!token.IsCancellationRequested)
                    {
                        Debug.LogWarning($"Reaction lookup failed: {e.Message}");
                        foreach (var id in ids)
                            if (!_reactionQueue.Contains(id))
                                _reactions.Remove(id);
                        continue;
                    }
                    if (token.IsCancellationRequested)
                        return;
                    foreach (var group in groups)
                        if (_reactions.ContainsKey(group.MessageId) && !_reactionQueue.Contains(group.MessageId))
                            _reactions[group.MessageId] = group.Reactions;
                    _previewUpdates.OnNext(Unit.Default);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (!token.IsCancellationRequested)
                    _fetchingReactions = false;
            }
        }

        private async UniTask LoadPreviewsAsync(string[] ids, CancellationToken token)
        {
            try
            {
                var results = await ChatApi.GetMessagesAsync(_roomId, ids, token);
                if (token.IsCancellationRequested)
                    return;
                foreach (var item in results)
                    _previews.TryAdd(item.Id, item);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception e) { Debug.LogWarning($"Chat reply lookup failed: {e.Message}"); }
            if (token.IsCancellationRequested)
                return;
            foreach (var id in ids)
            {
                _loadingPreviews.Remove(id);
                _previews.TryAdd(id, null); // Missing or failed. Retry on refresh.
            }
            _previewUpdates.OnNext(Unit.Default);
        }

        public string ReplyPreview(string id)
        {
            if (!_previews.TryGetValue(id, out var original))
                return "Loading original message…";
            if (original == null)
                return "Original message unavailable";
            if (original.Deleted)
                return "Original message deleted";
            return PreviewText(original);
        }

        public static string PreviewText(ChatMessageInfo message)
        {
            var sender = IsMine(message) ? "You" : message.SenderName ?? (message.Type == "system" ? "System" : "Player");
            var text = (message.Content ?? "").Replace('\n', ' ').Replace('\r', ' ');
            return $"{sender}: {text}";
        }

        private void ApplyLiveMessage(ChatMessageInfo message)
        {
            if (_previews.ContainsKey(message.Id) || _loadingPreviews.Contains(message.Id))
            {
                _previews[message.Id] = _previews.TryGetValue(message.Id, out var old) && old != null
                    ? NewerMessage(old, message) : message;
                _previewUpdates.OnNext(Unit.Default);
            }
            if (_replying.Value?.Id == message.Id)
                _replying.Value = message.Deleted ? null : NewerMessage(_replying.Value, message);
            if (message.Deleted && _editing.Value?.Id == message.Id)
                CancelEdit();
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
                : current.MutationSeqId != incoming.MutationSeqId ? current.MutationSeqId > incoming.MutationSeqId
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
                    if (current != null && !current.Deleted && (updated.MutationSeqId > 0
                            ? current.MutationSeqId < updated.MutationSeqId
                            : (current.EditedAt ?? 0) < updated.EditedAt))
                    {
                        _messages.Replace(m => m.Id == updated.Id, new ChatMessageInfo
                        {
                            Id = current.Id, RoomId = current.RoomId, Type = current.Type,
                            SeqId = current.SeqId, MutationSeqId = updated.MutationSeqId,
                            ReplyToMsgId = current.ReplyToMsgId, EditVersion = current.EditVersion,
                            ContentType = current.ContentType, Content = text, SenderId = current.SenderId,
                            SenderName = current.SenderName, SentAt = current.SentAt, EditedAt = updated.EditedAt,
                        });
                    }
                    _editing.Value = null;
                }
                else
                {
                    var sender = AuthService.Instance.PlayerSession;
                    var sent = await ChatApi.SendMessageAsync(roomId, text, token, _replying.Value?.Id);
                    if (token.IsCancellationRequested)
                        return;
                    ApplyLiveMessage(new ChatMessageInfo
                    {
                        Id = sent.Id,
                        RoomId = roomId,
                        SeqId = sent.SeqId,
                        ReplyToMsgId = sent.ReplyToMsgId,
                        Type = "user",
                        ContentType = "text",
                        Content = text,
                        SenderId = sender?.PlayerId,
                        SenderName = sender?.Name,
                        SentAt = sent.SentAt,
                    });
                }
                _replying.Value = null;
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

        public void BeginReply(ChatMessageInfo message)
        {
            if (!CanSend || message.Deleted || _isSending.Value)
                return;
            CancelEdit();
            _replying.Value = message;
        }

        public void BeginEdit(ChatMessageInfo message)
        {
            if (!IsMine(message) || message.Deleted || _isSending.Value)
                return;
            _replying.Value = null;
            _editing.Value = message;
            Draft.Value = message.Content ?? string.Empty;
        }

        public void CancelEdit()
        {
            _replying.Value = null;
            if (_editing.Value == null)
                return;
            _editing.Value = null;
            Draft.Value = string.Empty;
        }

        public UniTask<bool> ReportMessageAsync(ChatMessageInfo message, string reason) =>
            RunAsync(token => ChatApi.ReportMessageAsync(message.RoomId, message.Id, reason.Trim(), token));

        public async UniTask DeleteAsync(ChatMessageInfo message)
        {
            if (!IsMine(message) || message.Deleted || _roomStream is not { } stream)
                return;
            var roomId = _roomId;
            var token = stream.Token;
            if (!await RunAsync(_ => ChatApi.DeleteMessageAsync(roomId, message.Id, token)) || token.IsCancellationRequested)
                return;
            if (_replying.Value?.Id == message.Id)
                _replying.Value = null;
            if (_editing.Value?.Id == message.Id)
                CancelEdit();
            _messages.Replace(m => m.Id == message.Id, new ChatMessageInfo
            {
                Id = message.Id, RoomId = message.RoomId, Type = message.Type, ContentType = message.ContentType,
                SeqId = message.SeqId, MutationSeqId = message.MutationSeqId,
                ReplyToMsgId = message.ReplyToMsgId, EditVersion = message.EditVersion,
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
