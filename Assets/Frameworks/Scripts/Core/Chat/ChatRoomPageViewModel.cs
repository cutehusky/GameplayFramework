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
        private readonly HashSet<string> _failedReactions = new();
        private bool _fetchingReactions;
        private long _lastReactionMutationSeqId;
        private long _highestReactionMutationSeqId;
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
        public string RoomId => _roomId;
        private CancellationTokenSource _roomLifetime;
        private bool _ready;
        private bool _refreshNeeded;
        private bool _historyLoaded;
        private bool _readingSnapshot;
        private bool _syncing;
        private long _contiguousSeqId;
        internal ChatService.RoomHistory History { get; private set; }
        internal bool AwaitingLatest { get; private set; }
        internal long LatestSequence => Math.Max(_highestSeqId, _room.Value?.LastMessageSeqId ?? 0);
        private long _highestSeqId;

        public ReadOnlyReactiveProperty<ChatRoomInfo> Room => _room;

        // The own message being edited in the composer, or null when the composer sends a new message.
        public ReadOnlyReactiveProperty<ChatMessageInfo> Editing => _editing;

        public ReadOnlyReactiveProperty<bool> IsSending => _isSending;

        public ReactiveProperty<string> Draft { get; } = new(string.Empty);

        public PagedList<ChatMessageInfo> Messages => _messages;

        public ChatRoomPageViewModel()
        {
            _messages = new PagedList<ChatMessageInfo>(LoadHistoryAsync, MergeChatMessages);
            Disposables.Add(_room);
            Disposables.Add(_replying);
            Disposables.Add(_previewUpdates);
            _messages.Items.Subscribe(IndexMessages).AddTo(Disposables);
            Disposables.Add(_editing);
            Disposables.Add(_isSending);
            Disposables.Add(Draft);
            Disposables.Add(_messages);
        }

        private async UniTask<PageResult<ChatMessageInfo>> LoadHistoryAsync(string cursor, CancellationToken token)
        {
            var history = History;
            var page = await ChatApi.ListMessagesAsync(_roomId, cursor, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            if (cursor == null) MergeHistory(history, page);
            return page;
        }

        private static void MergeHistory(ChatService.RoomHistory history, PageResult<ChatMessageInfo> page)
        {
            if (history.Items.Count == 0) return;
            // The cursor belongs to the oldest retained message, not the freshly fetched page.
            if (page.Items.Count > 0 && history.Items[^1].SeqId < page.Items[^1].SeqId)
                page.NextCursor = history.NextCursor;
            page.Items.AddRange(history.Changes.Values);
            page.Items = MergeChatMessages(history.Items, page.Items);
        }

        // Called right after the page is shown (ChatRoomPage.Show).
        public void Open(string roomId) => StartRoom(roomId, true);

        private void StartRoom(string roomId, bool userOpened)
        {
            if (_roomId == null)
            {
                ChatService.Instance.Updates.Subscribe(RouteUpdate).AddTo(Disposables);
                ChatService.Instance.PlayersResolved.Subscribe(_ => _previewUpdates.OnNext(Unit.Default)).AddTo(Disposables);
            }
            if (_roomLifetime is { IsCancellationRequested: false } && _roomId == roomId)
            {
                if (userOpened) AwaitingLatest = true;
                return;
            }
            _roomLifetime?.Cancel();
            AwaitingLatest = userOpened;
            _roomId = roomId;
            History = ChatService.Instance.HistoryFor(roomId);
            var status = ChatService.Instance.Status(roomId);
            _highestReactionMutationSeqId = status?.LastReactionMutationSeqId ?? 0;
            _lastReactionMutationSeqId = 0;
            _lastMessageMutationSeqId = _highestMessageMutationSeqId = status?.LastMessageMutationSeqId ?? 0;
            if (History.Items.Count > 0)
                _lastMessageMutationSeqId = History.MutationSeqId;
            _previews.Clear();
            _loadingPreviews.Clear();
            _reactions.Clear();
            _reactionQueue.Clear();
            _failedReactions.Clear();
            _fetchingReactions = false;
            _replying.Value = null;
            _room.Value = null;
            _editing.Value = null;
            _isSending.Value = false;
            Draft.Value = string.Empty;
            _messages.Clear();
            _pendingLive.Clear();
            _ready = _refreshNeeded = _historyLoaded = _readingSnapshot = _syncing = false;
            _contiguousSeqId = 0;
            _highestSeqId = status?.LastSeqId ?? 0;
            _roomLifetime = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
            MaintainRoomAsync(roomId, _roomLifetime).Forget();
            // Opening a room can race its subscription. Load history immediately, then catch up on ready.
            _ready = true;
            RefreshAsync().Forget();
        }

        public UniTask RefreshAsync()
        {
            _refreshNeeded = true;
            return _roomLifetime is { } stream ? SynchronizeAsync(_roomId, stream.Token) : UniTask.CompletedTask;
        }

        private async UniTask MaintainRoomAsync(string roomId, CancellationTokenSource stream)
        {
            try
            {
                await RecoverLoopAsync(roomId, stream.Token);
            }
            catch (OperationCanceledException) when (stream.IsCancellationRequested) { }
            finally
            {
                stream.Cancel();
                if (ReferenceEquals(_roomLifetime, stream))
                {
                    _ready = false;
                    _roomLifetime = null;
                }
                stream.Dispose();
            }
        }

        public void LoadMore()
        {
            if (_historyLoaded && !_readingSnapshot && _messages.CanLoadMore && _roomLifetime is { } stream)
                LoadOlderAsync(stream.Token).Forget();
        }

        private async UniTask LoadOlderAsync(CancellationToken token)
        {
            await LoadMoreAsync(_messages);
            if (!token.IsCancellationRequested && !_readingSnapshot)
                FlushLiveMessages();
        }

        private void RouteUpdate(ChatRoomEventInfo update)
        {
            if (string.IsNullOrEmpty(_roomId))
                return;
            if (update.Kind == "subscribed")
            {
                if (!ChatService.Instance.IsJoined(_roomId) && _room.Value?.Active != false)
                    LeaveRoom(null);
                return;
            }
            if (!string.Equals(update.RoomId, _roomId, StringComparison.OrdinalIgnoreCase))
                return;
            if (update.Kind == "unsubscribed")
            {
                LeaveRoom(update);
                return;
            }
            if (update.Kind == "ready" && _roomLifetime is not { IsCancellationRequested: false })
                StartRoom(_roomId, false);
            if (_roomLifetime is { IsCancellationRequested: false } stream)
                ReceiveUpdate(update, stream.Token);
        }

        private void LeaveRoom(ChatRoomEventInfo update)
        {
            _roomLifetime?.Cancel();
            _ready = _historyLoaded = false;
            AwaitingLatest = false;
            History = null;
            CancelEdit();
            _pendingLive.Clear();
            var notice = update?.Message;
            _room.Value = new ChatRoomInfo
            {
                Id = _roomId, Type = "group", GroupId = update?.GroupId, Name = _room.Value?.Name ?? "Group",
                Active = false, LastMessage = notice
            };
            if (notice == null)
                _messages.Clear();
            else
                _messages.MergeItems(new[] { notice });
        }

        private void ReceiveUpdate(ChatRoomEventInfo update, CancellationToken token)
        {
            if (token.IsCancellationRequested || update == null)
                return;
            if (update.LastSeqId is { } head && head > _highestSeqId)
            {
                _highestSeqId = head;
                AwaitingLatest = true;
            }
            if (update.LastMessageMutationSeqId is { } mutation)
                _highestMessageMutationSeqId = Math.Max(_highestMessageMutationSeqId, mutation);
            if (update.Kind == "ready")
            {
                _ready = true;
                // A snapshot already in flight can predate ready. Reconcile its rows after loading.
                if (update.LastMessageMutationSeqId == null || update.LastReactionMutationSeqId == null)
                {
                    // A server from before mutation tracking requires a fresh snapshot.
                    RefreshLoadedReactions();
                    RefreshAsync().Forget();
                    return;
                }
            }
            if (update.LastReactionMutationSeqId is { } latest && latest > _highestReactionMutationSeqId)
            {
                _highestReactionMutationSeqId = latest;
                RefreshLoadedReactions();
            }
            else if (update.Kind is "ready" or "heartbeat")
            {
                foreach (var id in _failedReactions.ToArray())
                    QueueReactions(id);
            }
            if (update.Kind is "reaction_set" or "reaction_unset")
            {
                ReceiveReaction(update.MessageId, update.ReactionSeqId);
                return;
            }
            if (update.Message is { } message)
            {
                if (update.Kind == "new" && message.SeqId > _contiguousSeqId)
                    AwaitingLatest = true;
                ApplyLiveMessage(message);
                ObserveMutation(message.MutationSeqId);
            }

            if (_historyLoaded && (_lastMessageMutationSeqId < _highestMessageMutationSeqId ||
                                   _contiguousSeqId < _highestSeqId))
                SynchronizeAsync(_roomId, token).Forget();
        }

        private void ObserveMutation(long sequence)
        {
            if (sequence <= _lastMessageMutationSeqId) return;
            _highestMessageMutationSeqId = Math.Max(_highestMessageMutationSeqId, sequence);
            if (sequence != _lastMessageMutationSeqId + 1) return;
            _lastMessageMutationSeqId = sequence;
            SaveMutationProgress();
        }

        private void SaveMutationProgress()
        {
            // A buffered edit may still be lost if the page closes before the merge.
            if (_historyLoaded && _pendingLive.Count == 0 && History != null)
                History.MutationSeqId = _lastMessageMutationSeqId;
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
                        if (token.IsCancellationRequested || !_ready)
                            return;
                        _room.Value = room;
                        _highestSeqId = Math.Max(_highestSeqId, room.LastMessageSeqId);
                        ChatService.Instance.RecordSeen(roomId, room.LastSeenMessageSeqId);
                        var items = _messages.Items.CurrentValue;
                        if (items.Count > 0)
                            _highestSeqId = Math.Max(_highestSeqId, items[0].SeqId);
                        if (!_historyLoaded && items.Count > 0)
                            _contiguousSeqId = Math.Max(0, items[items.Count - 1].SeqId - 1);
                        _historyLoaded = true;
                        CommitReactionProgress();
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
                    try
                    {
                        await RefreshMessageMutationsAsync(roomId, token);
                        token.ThrowIfCancellationRequested();
                        _lastMessageMutationSeqId = Math.Max(_lastMessageMutationSeqId, through);
                        SaveMutationProgress();
                    }
                    catch (Exception e) when (!token.IsCancellationRequested)
                    {
                        // A failed edit lookup must not block forward history recovery.
                        Debug.LogWarning($"Chat mutation sync failed: {e.Message}");
                    }
                }

                if (_historyLoaded && _contiguousSeqId < _highestSeqId)
                    await CatchUpAsync(roomId, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception) { Debug.LogWarning($"Chat history sync failed: {exception.Message}"); }
            finally { if (!token.IsCancellationRequested) _syncing = false; }
        }

        private async UniTask CatchUpAsync(string roomId, CancellationToken token)
        {
            // Finish this gap without chasing a continuously advancing live head.
            var target = _highestSeqId;
            while (_ready && !token.IsCancellationRequested && _contiguousSeqId < target)
            {
                var after = _contiguousSeqId;
                var page = await ChatApi.CatchUpMessagesAsync(roomId, after, token);
                if (token.IsCancellationRequested || !_ready || page.Items.Count == 0)
                    return;

                _messages.MergeItems(page.Items);
                AdvanceSequence();
                // A stale or incomplete response must not spin or skip a missing position.
                if (_contiguousSeqId <= after || !page.HasMore)
                    return;
            }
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
                // Soft-deleted originals are returned as tombstones. Missing rows prove nothing.
                if (batch.Except(results.Select(m => m.Id)).Any())
                    throw new InvalidOperationException("Incomplete chat mutation batch. Retrying on the next sync.");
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
            if (_roomLifetime == null || _roomLifetime.IsCancellationRequested)
                return;
            History.Items = items;
            History.NextCursor = _messages.NextCursor;
            History.Changes.Clear();
            foreach (var item in items)
            {
                _previews[item.Id] = _previews.TryGetValue(item.Id, out var prior) && prior != null
                    ? NewerMessage(prior, item) : item;
                if (item.Deleted)
                {
                    _reactions.Remove(item.Id);
                    _reactionQueue.Remove(item.Id);
                    _failedReactions.Remove(item.Id);
                }
                else if (_reactions.TryAdd(item.Id, null))
                    QueueReactions(item.Id);
            }
            CommitReactionProgress();

            var missing = new List<string>();
            foreach (var item in items)
            {
                var id = item.ReplyToMsgId;
                if (!item.Deleted && !string.IsNullOrEmpty(id) && !_previews.ContainsKey(id) && _loadingPreviews.Add(id))
                    missing.Add(id);
            }
            for (var i = 0; i < missing.Count; i += 100)
                LoadPreviewsAsync(missing.GetRange(i, Math.Min(100, missing.Count - i)).ToArray(), _roomLifetime.Token).Forget();
        }

        public PlayerReaction[] ReactionsFor(string id) =>
            _reactions.TryGetValue(id, out var entries) ? entries : null;

        public static bool IsMyReaction(PlayerReaction entry) =>
            entry.PlayerId == AuthService.Instance.PlayerSession?.PlayerId;

        public async UniTask ChangeReactionAsync(string id, string reaction, bool add)
        {
            if (!CanSend || ReactionsFor(id) == null || _roomLifetime is not { } stream)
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

        private void ReceiveReaction(string id, long? sequence)
        {
            if (sequence is { } seq)
            {
                if (seq <= _lastReactionMutationSeqId || seq == _highestReactionMutationSeqId)
                    return;
                var missed = seq > _highestReactionMutationSeqId && seq - _highestReactionMutationSeqId > 1;
                _highestReactionMutationSeqId = Math.Max(seq, _highestReactionMutationSeqId);
                if (missed || string.IsNullOrEmpty(id))
                {
                    RefreshLoadedReactions();
                    return;
                }
            }
            // A late event during repair can invalidate a batch already in flight.
            if (id != null && _reactions.ContainsKey(id))
                QueueReactions(id);
            CommitReactionProgress();
        }

        private void CommitReactionProgress()
        {
            // The single reader owns its batch until it exits, even when the queue is empty.
            if (_historyLoaded && !_fetchingReactions && _reactionQueue.Count == 0 && _failedReactions.Count == 0)
                _lastReactionMutationSeqId = _highestReactionMutationSeqId;
        }

        private void RefreshLoadedReactions()
        {
            // Drop old pages too, so loading them again cannot reuse stale counts.
            _reactions.Clear();
            _reactionQueue.Clear();
            _failedReactions.Clear();
            foreach (var item in _messages.Items.CurrentValue)
                if (!item.Deleted && _reactions.TryAdd(item.Id, null))
                    QueueReactions(item.Id);
            CommitReactionProgress();
            _previewUpdates.OnNext(Unit.Default);
        }

        private void QueueReactions(string id)
        {
            if (_roomLifetime == null || _roomLifetime.IsCancellationRequested || !_reactions.ContainsKey(id))
                return;
            _failedReactions.Remove(id);
            _reactionQueue.Add(id);
            if (!_fetchingReactions)
                FetchReactionsAsync(_roomLifetime.Token).Forget();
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
                    if (_reactionQueue.Count == 0) break;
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
                        groups = null;
                    }
                    if (token.IsCancellationRequested)
                        return;
                    ApplyReactionBatch(ids, groups);
                    _previewUpdates.OnNext(Unit.Default);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    _fetchingReactions = false;
                    CommitReactionProgress();
                }
            }
        }

        private void ApplyReactionBatch(string[] ids, MessageReactions[] groups)
        {
            var results = new Dictionary<string, PlayerReaction[]>();
            if (groups != null)
                foreach (var group in groups)
                    if (group?.MessageId != null && group.Reactions != null)
                        results[group.MessageId] = group.Reactions;
            foreach (var id in ids)
            {
                if (!_reactions.ContainsKey(id) || _reactionQueue.Contains(id)) continue;
                // An empty array confirms the last removal. An omitted ID still needs a read.
                if (!results.TryGetValue(id, out var entries))
                    _failedReactions.Add(id);
                _reactions[id] = entries;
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
            // A quoted original can be outside the page and only become referenced during the load.
            foreach (var message in _pendingLive.Values)
            {
                if (_previews.TryGetValue(message.Id, out var prior))
                    _previews[message.Id] = prior == null ? message : NewerMessage(prior, message);
                else if (_loadingPreviews.Contains(message.Id))
                    _previews[message.Id] = message;
            }
            var live = _pendingLive.Values.Where(IsInWindow).ToList();
            var hadPending = _pendingLive.Count > 0;
            _pendingLive.Clear();
            _messages.MergeItems(live);
            if (hadPending) _previewUpdates.OnNext(Unit.Default);
            SaveMutationProgress();
            AdvanceSequence();
        }

        private void AdvanceSequence()
        {
            var items = _messages.Items.CurrentValue;
            if (items.Count == 0) return;
            _highestSeqId = Math.Max(_highestSeqId, items[0].SeqId);
            // Newest first. Skip the already contiguous tail, including older history pages.
            var lo = 0;
            var hi = items.Count;
            while (lo < hi)
            {
                var mid = lo + (hi - lo) / 2;
                if (items[mid].SeqId > _contiguousSeqId) lo = mid + 1;
                else hi = mid;
            }
            for (var i = lo - 1; i >= 0; i--)
            {
                var seqId = items[i].SeqId;
                if (seqId != _contiguousSeqId + 1)
                    break;
                _contiguousSeqId = seqId;
            }
        }

        internal void LatestVisible(long seqId)
        {
            if (!AwaitingLatest || !_historyLoaded || _readingSnapshot || seqId < LatestSequence ||
                seqId != _contiguousSeqId || !ChatService.Instance.IsRoomVisible(_roomId))
                return;
            AwaitingLatest = false;
            ChatService.Instance.MarkVisible(_roomId, seqId);
        }

        private static List<ChatMessageInfo> MergeChatMessages(IReadOnlyList<ChatMessageInfo> current,
            IReadOnlyList<ChatMessageInfo> incoming)
        {
            var byId = new Dictionary<string, ChatMessageInfo>(StringComparer.Ordinal);
            foreach (var message in current.Concat(incoming))
                byId[message.Id] = byId.TryGetValue(message.Id, out var prior) ? NewerMessage(prior, message) : message;
            return byId.Values.OrderByDescending(message => message.SeqId).ToList();
        }

        internal static ChatMessageInfo NewerMessage(ChatMessageInfo current, ChatMessageInfo incoming)
        {
            if (current.Deleted != incoming.Deleted ? current.Deleted
                : current.MutationSeqId != incoming.MutationSeqId ? current.MutationSeqId > incoming.MutationSeqId
                : (current.EditedAt ?? 0) != (incoming.EditedAt ?? 0) ? (current.EditedAt ?? 0) > (incoming.EditedAt ?? 0)
                : current.EditVersion > incoming.EditVersion)
                return current;
            incoming.SenderName ??= current.SenderName;
            incoming.Player ??= current.Player;
            return incoming;
        }

        public bool CanSend => _room.Value is { Active: true };

        private readonly HashSet<string> _requested = new();
        private readonly HashSet<string> _blocked = new();

        public static bool IsSelf(string id) => id != null && id == AuthService.Instance.PlayerSession?.PlayerId;

        public static string AvatarId(ChatMessageInfo message) => IsSelf(message.PlayerId)
            ? AuthService.Instance.PlayerSession?.AvatarId : message.Player?.AvatarId;

        public bool CanContact(ChatMessageInfo message) => message.Player is { IsBlocked: false }
            && !IsSelf(message.PlayerId) && !_blocked.Contains(message.PlayerId);

        public bool CanAddFriend(ChatMessageInfo message) => message.Player is { IsFriend: false }
            && CanContact(message) && !_requested.Contains(message.PlayerId);

        public async UniTask AddFriendAsync(ChatMessageInfo message)
        {
            var id = message.PlayerId;
            if (CanAddFriend(message) && await RunAsync(token => FriendApi.SendRequestAsync(id, cancellationToken: token)))
            {
                _requested.Add(id);
                _previewUpdates.OnNext(Unit.Default);
            }
        }

        public async UniTask BlockPlayerAsync(ChatMessageInfo message)
        {
            var id = message.PlayerId;
            if (!CanContact(message) || !await RunAsync(token => FriendApi.BlockAsync(id, token)))
                return;
            _blocked.Add(id);
            await RefreshAsync();
        }

        public static bool IsMine(ChatMessageInfo message) =>
            message.SenderId != null && message.SenderId == AuthService.Instance.PlayerSession?.PlayerId;

        // Sends the draft, or saves it as the edited message's new text.
        public async UniTask SendAsync()
        {
            var text = Draft.Value?.Trim();
            if (string.IsNullOrEmpty(text) || _isSending.Value || !CanSend || _roomLifetime is not { } stream)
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
                        ApplyLiveMessage(new ChatMessageInfo
                        {
                            Id = current.Id, RoomId = current.RoomId, Type = current.Type,
                            SeqId = current.SeqId, MutationSeqId = updated.MutationSeqId,
                            ReplyToMsgId = current.ReplyToMsgId, EditVersion = current.EditVersion,
                            ContentType = current.ContentType, Content = text, SenderId = current.SenderId,
                            SenderName = current.SenderName, Player = current.Player, SentAt = current.SentAt, EditedAt = updated.EditedAt,
                        });
                        ObserveMutation(updated.MutationSeqId);
                    }
                    _editing.Value = null;
                }
                else
                {
                    var sender = AuthService.Instance.PlayerSession;
                    var sent = await ChatApi.SendMessageAsync(roomId, text, token, _replying.Value?.Id);
                    if (token.IsCancellationRequested)
                        return;
                    ChatService.Instance.RecordSeen(roomId, sent.SeqId);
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
            if (!IsMine(message) || message.Deleted || _roomLifetime is not { } stream)
                return;
            var roomId = _roomId;
            var token = stream.Token;
            if (!await RunAsync(_ => ChatApi.DeleteMessageAsync(roomId, message.Id, token)) || token.IsCancellationRequested)
                return;
            if (_replying.Value?.Id == message.Id)
                _replying.Value = null;
            if (_editing.Value?.Id == message.Id)
                CancelEdit();
            ApplyLiveMessage(new ChatMessageInfo
            {
                Id = message.Id, RoomId = message.RoomId, Type = message.Type, ContentType = message.ContentType,
                SeqId = message.SeqId, MutationSeqId = message.MutationSeqId,
                ReplyToMsgId = message.ReplyToMsgId, EditVersion = message.EditVersion,
                SenderId = message.SenderId, SenderName = message.SenderName, Player = message.Player, SentAt = message.SentAt,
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
