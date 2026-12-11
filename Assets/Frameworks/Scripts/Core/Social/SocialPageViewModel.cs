using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    public enum SocialTab
    {
        Friends,
        FindPlayers
    }

    // The Social page: the player's friends (with private notes), finding players by name or ID and sending them
    // friend requests, plus the ways into friend requests and the blocked list. Both lists load page by page.
    public class SocialPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<SocialTab> _tab = new(SocialTab.Friends);
        private readonly SortChoice _friendSort =
            new((FriendSorts.Name, "Name"), (FriendSorts.Recent, "Recently added"));
        private readonly PagedList<FriendInfo> _friends;
        private readonly ReactiveProperty<FriendInfo> _editingNoteFor = new(null);
        private readonly PagedList<PlayerSearchResult> _results = new();
        private readonly ReactiveProperty<bool> _hasSearched = new(false);
        private readonly ReactiveProperty<PlayerSearchResult> _adding = new(null);
        private readonly HashSet<string> _requested = new();

        public ReadOnlyReactiveProperty<SocialTab> Tab => _tab;

        // ---- Friends tab ----
        // In the order of the sort button (by name by default).
        public PagedList<FriendInfo> Friends => _friends;
        // The friend whose note is being edited, or null when the note dialog is closed.
        public ReadOnlyReactiveProperty<FriendInfo> EditingNoteFor => _editingNoteFor;
        public ReactiveProperty<string> NoteDraft { get; } = new(string.Empty);

        // ---- Find players tab ----
        public ReactiveProperty<string> SearchQuery { get; } = new(string.Empty);
        public PagedList<PlayerSearchResult> SearchResults => _results;
        // False until the first search, so the page can show a hint instead of "No players found".
        public ReadOnlyReactiveProperty<bool> HasSearched => _hasSearched;
        // The player in the "Add friend" dialog, or null when it is closed.
        public ReadOnlyReactiveProperty<PlayerSearchResult> AddingPlayer => _adding;
        public ReactiveProperty<string> RequestMessage { get; } = new(string.Empty);

        public SocialPageViewModel()
        {
            _friends = new PagedList<FriendInfo>((cursor, token) =>
                FriendApi.ListFriendsAsync(cursor: cursor, sort: _friendSort.Value, cancellationToken: token));
            Disposables.Add(_friendSort);
            Disposables.Add(_tab);
            Disposables.Add(_friends);
            Disposables.Add(_editingNoteFor);
            Disposables.Add(_results);
            Disposables.Add(_hasSearched);
            Disposables.Add(_adding);
            Disposables.Add(NoteDraft);
            Disposables.Add(SearchQuery);
            Disposables.Add(RequestMessage);
            ShowSort();
        }

        // Search results come back by name only, so only the friends list has a sort button.
        protected override SortChoice CurrentSort => _tab.Value == SocialTab.Friends ? _friendSort : null;

        protected override UniTask ReloadForSortAsync() => RefreshAsync();

        public override void OnPageShown()
        {
            if (_tab.Value == SocialTab.Friends)
                RefreshAsync().Forget();
        }

        public void ShowTab(SocialTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab)
                return;
            _tab.Value = tab;
            ShowSort();
            if (tab == SocialTab.Friends)
                RefreshAsync().Forget();
        }

        public void OpenRequests() => UIManager.Instance.ShowPage<FriendRequestsPage>();

        public void OpenBlocked() => UIManager.Instance.ShowPage<BlockedPlayersPage>();

        // The list of the current tab, for the page's list view.
        public void LoadMore()
        {
            if (_tab.Value == SocialTab.Friends)
            {
                if (_friends.CanLoadMore)
                    LoadMoreAsync(_friends).Forget();
            }
            else if (_results.CanLoadMore)
                LoadMoreAsync(_results).Forget();
        }

        // ---- Friends ----

        public async UniTask RefreshAsync()
        {
            if (_tab.Value == SocialTab.FindPlayers)
            {
                if (_hasSearched.Value)
                    await SearchAsync();
                return;
            }

            await LoadAsync(token => _friends.ReloadAsync(token));
        }

        public async UniTask RemoveAsync(FriendInfo friend)
        {
            if (await RunAsync(token => FriendApi.RemoveFriendAsync(friend.PlayerId, token)))
                RemoveFromList(friend);
        }

        public async UniTask BlockAsync(FriendInfo friend)
        {
            if (await RunAsync(token => FriendApi.BlockAsync(friend.PlayerId, token)))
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
                ShowError($"The note must be at most {FriendApi.MaxTextLength} characters.");
                return;
            }

            if (!await RunAsync(token => FriendApi.SetNoteAsync(friend.PlayerId, note, token)))
                return;

            _editingNoteFor.Value = null;
            // Replace the row's data so the list shows the new note.
            _friends.Replace(item => item.PlayerId == friend.PlayerId, new FriendInfo
            {
                PlayerId = friend.PlayerId,
                Name = friend.Name,
                Since = friend.Since,
                Note = note.Length == 0 ? null : note
            });
        }

        public static string DisplayName(FriendInfo friend) =>
            string.IsNullOrEmpty(friend.Name) ? friend.PlayerId : friend.Name;

        private void RemoveFromList(FriendInfo friend)
        {
            if (_editingNoteFor.Value?.PlayerId == friend.PlayerId)
                _editingNoteFor.Value = null;
            _friends.RemoveAll(item => item.PlayerId == friend.PlayerId);
        }

        // ---- Find players ----

        // True once a friend request to this player was sent from this page.
        public bool IsRequested(PlayerSearchResult player) => _requested.Contains(player.Id);

        public async UniTask SearchAsync()
        {
            var query = SearchQuery.Value?.Trim() ?? string.Empty;
            if (query.Length < PlayerProfileApi.SearchMinLength && !Guid.TryParse(query, out _))
            {
                ShowError($"Enter at least {PlayerProfileApi.SearchMinLength} characters of a name, or a player ID.");
                return;
            }

            await LoadAsync(async token =>
            {
                await _results.ReloadAsync(token, (cursor, pageToken) =>
                    PlayerProfileApi.SearchPlayersAsync(query, cursor, cancellationToken: pageToken));
                _hasSearched.Value = true;
            });
        }

        public void OpenAdd(PlayerSearchResult player)
        {
            RequestMessage.Value = string.Empty;
            _adding.Value = player;
        }

        public void CloseAdd() => _adding.Value = null;

        public async UniTask SendRequestAsync()
        {
            if (_adding.Value is not { } player)
                return;
            var message = RequestMessage.Value?.Trim();
            if (message?.Length > FriendApi.MaxTextLength)
            {
                ShowError($"The message must be at most {FriendApi.MaxTextLength} characters.");
                return;
            }

            if (!await RunAsync(token => FriendApi.SendRequestAsync(player.Id,
                    string.IsNullOrEmpty(message) ? null : message, token)))
                return;
            _requested.Add(player.Id);
            _adding.Value = null;
            // Re-render so the row shows "Request sent".
            _results.Touch();
        }
    }
}
