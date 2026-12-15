using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.Utils;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Chat
{
    // The authenticated player owns one connection, independent of the navigation stack.
    public sealed class ChatService : AutoRegisterGlobalSingleton<ChatService>
    {
        private readonly Subject<ChatRoomEventInfo> _updates = new();
        private readonly Subject<Unit> _playersResolved = new();
        private readonly Subject<Unit> _unreadChanged = new();
        private readonly Dictionary<string, ChatRoomEventInfo> _rooms = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ChatMessageInfo> _unread = new(StringComparer.OrdinalIgnoreCase);
        private sealed class SeenState
        {
            public long Confirmed;
            public long Pending;
            public bool Saving;
        }
        private readonly Dictionary<string, SeenState> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RoomHistory> _history = new(StringComparer.OrdinalIgnoreCase);

        // Only rooms opened in this session retain history. Fold background events into the
        // next snapshot without sorting the entire history on every SSE notification.
        internal sealed class RoomHistory
        {
            internal IReadOnlyList<ChatMessageInfo> Items = Array.Empty<ChatMessageInfo>();
            internal string NextCursor;
            internal long AnchorSeqId;
            internal float Offset;
            internal long MutationSeqId;
            internal readonly Dictionary<string, ChatMessageInfo> Changes = new();

            internal void Receive(ChatMessageInfo message)
            {
                if (Items.Count == 0 || message.SeqId < Items[Items.Count - 1].SeqId) return;
                Changes[message.Id] = Changes.TryGetValue(message.Id, out var old)
                    ? ChatRoomPageViewModel.NewerMessage(old, message) : message;
            }
        }

        internal RoomHistory HistoryFor(string id)
        {
            if (!_history.TryGetValue(id, out var history))
                _history[id] = history = new RoomHistory();
            return history;
        }
        private List<ChatMessageInfo> _pending = new();
        private CancellationTokenSource _session;
        private ChatNotificationToggle _toggle;
        private string _playerId;

        public Observable<ChatRoomEventInfo> Updates => _updates;
        public Observable<Unit> PlayersResolved => _playersResolved;
        public Observable<Unit> UnreadChanged => _unreadChanged;
        public bool Subscribed { get; private set; }
        public bool IsJoined(string roomId) => _rooms.ContainsKey(roomId);
        internal ChatRoomEventInfo Status(string roomId) => _rooms.TryGetValue(roomId, out var status) ? status : null;
        internal Dictionary<string, long> CaptureMessageMutations() =>
            _rooms.ToDictionary(pair => pair.Key, pair => pair.Value.LastMessageMutationSeqId ?? 0,
                StringComparer.OrdinalIgnoreCase);
        public bool IsUnread(string roomId) => _unread.ContainsKey(roomId);

        public long UnreadCount(ChatRoomInfo room)
        {
            var through = room.LastSeenMessageSeqId;
            if (_seen.TryGetValue(room.Id, out var state))
                through = Math.Max(through, Math.Max(state.Confirmed, state.Pending));
            return Math.Max(0L, room.LastMessageSeqId - through);
        }

        private SeenState SeenFor(string id)
        {
            if (!_seen.TryGetValue(id, out var state))
                _seen[id] = state = new SeenState();
            return state;
        }

        internal void RecordSeen(string id, long seqId)
        {
            var state = SeenFor(id);
            if (seqId <= state.Confirmed) return;
            state.Confirmed = seqId;
            if (_unread.TryGetValue(id, out var preview) && preview.SeqId <= seqId)
                MarkRead(id);
            else if (seqId > state.Pending)
                _unreadChanged.OnNext(Unit.Default);
        }

        public override void OnInstanceInitialize()
        {
#if !UNITY_SERVER
            var auth = AuthService.Instance;
            auth.SignedIn += StartSession;
            auth.SignedOut += StopSession;
            if (auth.ApiClient != null && auth.PlayerSession != null)
                StartSession(auth.PlayerSession);
#endif
        }

        public override void OnInstanceDestroy()
        {
            AuthService.Instance.SignedIn -= StartSession;
            AuthService.Instance.SignedOut -= StopSession;
            StopSession();
            _updates.Dispose();
            _playersResolved.Dispose();
            _unreadChanged.Dispose();
        }

        private void StartSession(PlayerSession player)
        {
            StopSession();
            _playerId = player.PlayerId;
            _session = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            ListenAsync(_session.Token).Forget();
        }

        private void StopSession()
        {
            _session?.Cancel();
            _session?.Dispose();
            _session = null;
            _playerId = null;
            _pending = new();
            _rooms.Clear();
            _unread.Clear();
            _seen.Clear();
            _history.Clear();
            Subscribed = false;
            _toggle?.Dispose();
            _toggle = null;
        }

        private async UniTask ListenAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
                connection.CancelAfter(TimeSpan.FromSeconds(45));
                try
                {
                    await ChatApi.ListenAsync(update =>
                    {
                        if (connection.IsCancellationRequested || update == null)
                            return;
                        connection.CancelAfter(TimeSpan.FromSeconds(45));
                        Receive(update, token);
                    }, connection.Token);
                }
                catch (OperationCanceledException) when (connection.IsCancellationRequested) { }
                catch (RestApiException e) when (e.StatusCode is 401 or 403 or 404)
                {
                    if (!token.IsCancellationRequested)
                        Debug.LogWarning($"Chat stream unavailable (HTTP {e.StatusCode}).");
                    return;
                }
                catch (Exception e) { Debug.LogWarning($"Chat stream disconnected: {e.Message}"); }
                if (token.IsCancellationRequested)
                    return;
                Subscribed = false;
                _rooms.Clear();
                await UniTask.Delay(1500, ignoreTimeScale: true, cancellationToken: token);
            }
        }

        private void Receive(ChatRoomEventInfo update, CancellationToken token)
        {
            var id = update.RoomId;
            if (update.Kind == "subscribed")
            {
                Subscribed = true;
                foreach (var missing in _unread.Keys.Where(key => !_rooms.ContainsKey(key)).ToArray())
                    _unread.Remove(missing);
                foreach (var missing in _history.Keys.Where(key => !_rooms.ContainsKey(key)).ToArray())
                    _history.Remove(missing);
                RenderUnread();
            }
            else if (string.IsNullOrEmpty(id))
                return;
            else if (update.Kind == "unsubscribed")
            {
                _rooms.Remove(id);
                _seen.Remove(id);
                _history.Remove(id);
                MarkRead(id);
            }
            else
            {
                if (update.Kind is "ready" or "heartbeat")
                    _rooms[id] = update;
                if (update.Message is { } message)
                {
                    ChatApi.PrepareNotice(message);
                    if (_history.TryGetValue(id, out var history))
                        history.Receive(message);
                    if (!message.Deleted && message.PlayerId != null &&
                        (message.NoticePlayerId != null || message.PlayerId != _playerId))
                    {
                        _pending.Add(message);
                        if (_pending.Count == 1)
                            ResolvePlayersAsync(_pending, token).Forget();
                    }
                    if (update.Kind == "new" && message.Type == "user" && message.SenderId == _playerId)
                        RecordSeen(id, message.SeqId);
                    if (UpdateUnread(_unread, update, _playerId, VisibleRoom()?.RoomId))
                        RenderUnread();
                }
            }
            _updates.OnNext(update);
        }

        private async UniTask ResolvePlayersAsync(List<ChatMessageInfo> batch, CancellationToken token)
        {
            await UniTask.NextFrame();
            if (token.IsCancellationRequested) return;
            _pending = new();
            await ChatApi.ResolvePlayersAsync(batch, token);
            if (!token.IsCancellationRequested)
                _playersResolved.OnNext(Unit.Default);
        }

        private static ChatRoomPage VisibleRoom()
        {
            var ui = UIManager.Instance;
            var top = ui != null ? ui.GetTopPage() : null;
            return top != null && top.TryGetComponent<ChatRoomPage>(out var page) ? page : null;
        }

        // Keep one preview per unread conversation. Editing a read message must not reopen it.
        private static bool UpdateUnread(Dictionary<string, ChatMessageInfo> unread, ChatRoomEventInfo update,
            string playerId, string visibleRoom)
        {
            var id = update.RoomId;
            if (string.Equals(id, visibleRoom, StringComparison.OrdinalIgnoreCase))
                return unread.Remove(id);
            var message = update.Message;
            if (message.Type != "user" || message.SenderId == playerId)
                return false;
            if (unread.TryGetValue(id, out var last))
            {
                if (last.Id == message.Id)
                {
                    if (message.MutationSeqId <= last.MutationSeqId) return false;
                    if (message.Deleted) return unread.Remove(id);
                    unread[id] = message;
                    return true;
                }
                if (message.SeqId <= last.SeqId) return false;
            }
            if (update.Kind != "new" || message.Deleted) return false;
            unread[id] = message;
            return true;
        }

        internal bool IsRoomVisible(string id) => Application.isFocused &&
            string.Equals(VisibleRoom()?.RoomId, id, StringComparison.OrdinalIgnoreCase);

        internal void MarkVisible(string id, long seqId)
        {
            if (_session == null || !IsRoomVisible(id)) return;
            if (_unread.TryGetValue(id, out var preview) && preview.SeqId <= seqId)
                MarkRead(id);
            var state = SeenFor(id);
            if (seqId <= Math.Max(state.Confirmed, state.Pending)) return;
            state.Pending = seqId;
            _unreadChanged.OnNext(Unit.Default);
            if (!state.Saving)
                SaveSeenAsync(id, state, _session.Token).Forget();
        }

        // Keep writes alive across page navigation and combine updates during bursts.
        private async UniTask SaveSeenAsync(string id, SeenState state, CancellationToken token)
        {
            state.Saving = true;
            try
            {
                while (state.Pending > state.Confirmed)
                {
                    await UniTask.Delay(250, ignoreTimeScale: true, cancellationToken: token);
                    if (!_seen.TryGetValue(id, out var current) || current != state ||
                        state.Pending <= state.Confirmed) return;
                    var through = state.Pending;
                    await ChatApi.SetSeenAsync(id, through, token);
                    state.Confirmed = Math.Max(state.Confirmed, through);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e)
            {
                Debug.LogWarning($"Chat read position update failed: {e.Message}");
                await UniTask.Delay(3000, ignoreTimeScale: true, cancellationToken: token);
                state.Pending = 0;
                _unreadChanged.OnNext(Unit.Default);
            }
            finally { state.Saving = false; }
        }

        private void MarkRead(string roomId)
        {
            if (_unread.Remove(roomId))
                RenderUnread();
        }

        private void RenderUnread()
        {
            _unreadChanged.OnNext(Unit.Default);
            if (_unread.Count == 0)
            {
                _toggle?.Hide();
                return;
            }
            if (UIManager.Instance == null || UIManager.Instance.canvas == null)
                return;
            _toggle ??= new ChatNotificationToggle(UIManager.Instance.OverlayRoot());
            _toggle.Show(_unread.Count, _unread.Values.OrderByDescending(m => m.SentAt).First());
        }
    }
}
