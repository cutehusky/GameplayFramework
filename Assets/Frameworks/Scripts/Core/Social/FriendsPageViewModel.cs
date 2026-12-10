using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    // The player's friends with their private notes, and sending a friend request by player ID.
    public class FriendsPageViewModel : SocialPageViewModel
    {
        private readonly ReactiveProperty<IReadOnlyList<FriendInfo>> _friends = new(Array.Empty<FriendInfo>());
        private readonly ReactiveProperty<FriendInfo> _editingNoteFor = new(null);

        public ReadOnlyReactiveProperty<IReadOnlyList<FriendInfo>> Friends => _friends;
        public ReactiveProperty<string> NewFriendId { get; } = new(string.Empty);
        public ReactiveProperty<string> NewRequestMessage { get; } = new(string.Empty);

        // The friend whose note is being edited, or null when the note editor is closed.
        public ReadOnlyReactiveProperty<FriendInfo> EditingNoteFor => _editingNoteFor;
        public ReactiveProperty<string> NoteDraft { get; } = new(string.Empty);

        public FriendsPageViewModel()
        {
            Disposables.Add(_friends);
            Disposables.Add(_editingNoteFor);
            Disposables.Add(NewFriendId);
            Disposables.Add(NewRequestMessage);
            Disposables.Add(NoteDraft);
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public async UniTask RefreshAsync() => await RunAsync(async token =>
        {
            var friends = await FriendApi.ListFriendsAsync(cancellationToken: token);
            friends.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            _friends.Value = friends;
        });

        public async UniTask SendRequestAsync()
        {
            var id = NewFriendId.Value?.Trim() ?? string.Empty;
            if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty)
            {
                SetStatus("Enter the player ID of the person you want to add.");
                return;
            }

            var message = NewRequestMessage.Value?.Trim();
            if (message?.Length > FriendApi.MaxTextLength)
            {
                SetStatus($"The message must be at most {FriendApi.MaxTextLength} characters.");
                return;
            }

            if (await RunAsync(token => FriendApi.SendRequestAsync(guid.ToString("D"),
                    string.IsNullOrEmpty(message) ? null : message, token), "Friend request sent."))
            {
                NewFriendId.Value = string.Empty;
                NewRequestMessage.Value = string.Empty;
            }
        }

        public async UniTask RemoveAsync(FriendInfo friend)
        {
            if (await RunAsync(token => FriendApi.RemoveFriendAsync(friend.PlayerId, token),
                    $"Removed {DisplayName(friend)} from your friends."))
                RemoveFromList(friend);
        }

        public async UniTask BlockAsync(FriendInfo friend)
        {
            if (await RunAsync(token => FriendApi.BlockAsync(friend.PlayerId, token),
                    $"Blocked {DisplayName(friend)}."))
                RemoveFromList(friend);
        }

        public void BeginEditNote(FriendInfo friend)
        {
            if (IsBusy.CurrentValue)
                return;
            NoteDraft.Value = friend.Note ?? string.Empty;
            _editingNoteFor.Value = friend;
        }

        public void CancelEditNote() => _editingNoteFor.Value = null;

        public async UniTask SaveNoteAsync()
        {
            var friend = _editingNoteFor.Value;
            if (friend == null)
                return;
            var note = NoteDraft.Value?.Trim() ?? string.Empty;
            if (note.Length > FriendApi.MaxTextLength)
            {
                SetStatus($"The note must be at most {FriendApi.MaxTextLength} characters.");
                return;
            }

            if (!await RunAsync(token => FriendApi.SetNoteAsync(friend.PlayerId, note, token),
                    note.Length == 0 ? "Note cleared." : "Note saved."))
                return;

            _editingNoteFor.Value = null;
            // Replace the row's data so the list shows the new note.
            var list = new List<FriendInfo>(_friends.Value);
            var index = list.FindIndex(item => item.PlayerId == friend.PlayerId);
            if (index >= 0)
            {
                list[index] = new FriendInfo
                {
                    PlayerId = friend.PlayerId,
                    Name = friend.Name,
                    Since = friend.Since,
                    Note = note.Length == 0 ? null : note
                };
                _friends.Value = list;
            }
        }

        public static string DisplayName(FriendInfo friend) =>
            string.IsNullOrEmpty(friend.Name) ? friend.PlayerId : friend.Name;

        private void RemoveFromList(FriendInfo friend)
        {
            if (_editingNoteFor.Value?.PlayerId == friend.PlayerId)
                _editingNoteFor.Value = null;
            var list = new List<FriendInfo>(_friends.Value);
            list.RemoveAll(item => item.PlayerId == friend.PlayerId);
            _friends.Value = list;
        }
    }
}
