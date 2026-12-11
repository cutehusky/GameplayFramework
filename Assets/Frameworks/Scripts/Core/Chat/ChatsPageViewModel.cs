using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // The signed-in player's direct and group chats, most recently active first, page by page.
    public class ChatsPageViewModel : BackendPageViewModel
    {
        private readonly PagedList<ChatRoomInfo> _rooms =
            new((cursor, token) => ChatApi.ListRoomsAsync(cursor, cancellationToken: token));

        public PagedList<ChatRoomInfo> Rooms => _rooms;

        public ChatsPageViewModel()
        {
            Disposables.Add(_rooms);
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public async UniTask RefreshAsync() => await LoadAsync(token => _rooms.ReloadAsync(token));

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
