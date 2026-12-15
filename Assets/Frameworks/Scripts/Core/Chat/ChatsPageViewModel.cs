using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Chat
{
    // The signed-in player's direct and group chats, most recently active first, page by page.
    public class ChatsPageViewModel : BackendPageViewModel
    {
        private readonly PagedList<ChatRoomInfo> _rooms =
            new(async (cursor, token) =>
            {
                // Only counters observed before the request are covered by its snapshot.
                var before = ChatService.Instance.CaptureMessageMutations();
                var page = await ChatApi.ListRoomsAsync(cursor, cancellationToken: token);
                foreach (var room in page.Items)
                    if (before.TryGetValue(room.Id, out var through))
                        room.PreviewMutationSeqId = through;
                return page;
            }, MergeRooms);
        private readonly Dictionary<string, ChatMessageInfo> _fetching = new();
        private readonly Dictionary<string, ChatRoomEventInfo> _duringReload = new();
        private bool _bound;

        public PagedList<ChatRoomInfo> Rooms => _rooms;

        public ChatsPageViewModel() => Disposables.Add(_rooms);

        public override void OnPageShown()
        {
            if (!_bound)
            {
                _bound = true;
                ChatService.Instance.Updates.Subscribe(Receive).AddTo(Disposables);
                ChatService.Instance.PlayersResolved.Subscribe(_ => _rooms.Touch()).AddTo(Disposables);
                ChatService.Instance.UnreadChanged.Subscribe(_ => _rooms.Touch()).AddTo(Disposables);
            }
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            if (IsBusy.CurrentValue) return;
            await LoadAsync(token => _rooms.ReloadAsync(token));
            if (Lifetime.IsCancellationRequested) return;
            foreach (var update in _duringReload.Values)
                Apply(update);
            _duringReload.Clear();
        }

        private void Receive(ChatRoomEventInfo update)
        {
            if (update.Kind == "heartbeat")
            {
                // Repair missed previews without fetching every unpaged room on each heartbeat.
                if (!IsLoading.CurrentValue &&
                    _rooms.Items.CurrentValue.FirstOrDefault(item => item.Id == update.RoomId) is { } room &&
                    (update.LastSeqId > room.LastMessageSeqId ||
                     update.LastMessageMutationSeqId > room.PreviewMutationSeqId) &&
                    _fetching.TryAdd(room.Id, null))
                    FetchRoomAsync(room.Id).Forget();
                return;
            }
            if (update.Kind == "subscribed")
            {
                // A reconnect can miss messages or room removals outside the current page.
                RefreshAsync().Forget();
                return;
            }
            if (update.Kind is not ("new" or "edited" or "deleted" or "unsubscribed") &&
                !(update.Kind == "ready" && ChatService.Instance.Subscribed))
                return;
            if (IsLoading.CurrentValue)
            {
                if (!_duringReload.TryGetValue(update.RoomId, out var prior) || prior.Message == null ||
                    update.Message == null || IsNewer(update.Message, prior.Message))
                    _duringReload[update.RoomId] = update;
                return;
            }
            Apply(update);
        }

        private void Apply(ChatRoomEventInfo update)
        {
            var id = update.RoomId;
            if (update.Kind == "unsubscribed")
            {
                _rooms.RemoveAll(room => room.Id == id);
                return;
            }
            var room = _rooms.Items.CurrentValue.FirstOrDefault(item => item.Id == id);
            if (room == null)
            {
                if (_fetching.TryGetValue(id, out var pending))
                {
                    if (IsNewer(update.Message, pending))
                        _fetching[id] = update.Message;
                }
                else if (update.Kind is "new" or "ready")
                {
                    _fetching.Add(id, update.Message);
                    FetchRoomAsync(id).Forget();
                }
                return;
            }
            if (update.Message is { } message && message.MutationSeqId == room.PreviewMutationSeqId + 1)
                room.PreviewMutationSeqId = message.MutationSeqId;
            if (ApplyPreview(room, update.Message))
                _rooms.MergeItems(new[] { room });
        }

        private async UniTask FetchRoomAsync(string id)
        {
            try
            {
                var through = ChatService.Instance.Status(id)?.LastMessageMutationSeqId ?? 0;
                var room = await ChatApi.GetRoomAsync(id, Lifetime);
                room.PreviewMutationSeqId = through;
                await ChatApi.ResolvePlayersAsync(new[] { room.LastMessage }, Lifetime);
                if (!Lifetime.IsCancellationRequested && ChatService.Instance.IsJoined(id))
                {
                    ApplyPreview(room, _fetching[id]);
                    _rooms.MergeItems(new[] { room });
                }
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"Chat preview lookup failed: {e.Message}"); }
            finally { _fetching.Remove(id); }
        }

        private static bool IsNewer(ChatMessageInfo next, ChatMessageInfo current) =>
            next != null && (current == null || next.SeqId > current.SeqId ||
                next.SeqId == current.SeqId && next.MutationSeqId > current.MutationSeqId);

        private static bool ApplyPreview(ChatRoomInfo room, ChatMessageInfo message)
        {
            if (!IsNewer(message, room.LastMessage))
                return false;
            room.LastMessage = message;
            room.LastMessageSeqId = Math.Max(room.LastMessageSeqId, message.SeqId);
            room.LastActivityAt = Math.Max(room.LastActivityAt, message.SentAt);
            return true;
        }

        private static IReadOnlyList<ChatRoomInfo> MergeRooms(IReadOnlyList<ChatRoomInfo> current,
            IReadOnlyList<ChatRoomInfo> incoming)
        {
            var rooms = current.ToDictionary(room => room.Id);
            foreach (var room in incoming)
            {
                if (rooms.TryGetValue(room.Id, out var old))
                {
                    room.LastSeenMessageSeqId = Math.Max(room.LastSeenMessageSeqId, old.LastSeenMessageSeqId);
                    room.LastMessageSeqId = Math.Max(room.LastMessageSeqId, old.LastMessageSeqId);
                    room.PreviewMutationSeqId = Math.Max(room.PreviewMutationSeqId, old.PreviewMutationSeqId);
                    ApplyPreview(room, old.LastMessage);
                }
                rooms[room.Id] = room;
            }
            return rooms.Values.OrderByDescending(room => room.LastActivityAt)
                .ThenByDescending(room => room.Id, StringComparer.Ordinal).ToList();
        }

        public void LoadMore()
        {
            if (_rooms.CanLoadMore)
                LoadMoreAsync(_rooms).Forget();
        }

        public void OpenRoom(ChatRoomInfo room) => ChatRoomPage.Show(room.Id);

        // "Ann: see you there", "Message deleted" or "No messages yet", for the row under the room's name.
        public static string Preview(ChatRoomInfo room)
        {
            var message = room.LastMessage;
            var text = message switch
            {
                null => "No messages yet",
                { Deleted: true } => "Message deleted",
                _ when room.IsDirect || string.IsNullOrEmpty(message.SenderName) => message.Content,
                _ => $"{message.SenderName}: {message.Content}",
            };
            var when = FormatTime(message?.SentAt ?? room.LastActivityAt);
            var state = room.Active ? string.Empty : " · can't send";
            return $"{UIUtil.EscapeRichText(Shorten(text, 80))}  ·  {when}{state}";
        }

        // Today: "14:05"; otherwise the short date.
        public static string FormatTime(long unixMilliseconds)
        {
            var time = DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds).LocalDateTime;
            return time.Date == DateTime.Now.Date ? time.ToString("t") : time.ToString("d");
        }

        private static string Shorten(string text, int max)
        {
            text = (text ?? string.Empty).Replace('\n', ' ');
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }
    }
}
