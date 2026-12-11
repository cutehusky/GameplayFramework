using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;

namespace Frameworks.Scripts.Core.Social
{
    // The players the signed-in player has blocked (most recent first or by name, page by page), with unblocking.
    public class BlockedPlayersPageViewModel : BackendPageViewModel
    {
        private readonly SortChoice _sort = new((FriendSorts.Recent, "Recent"), (FriendSorts.Name, "Name"));
        private readonly PagedList<BlockedPlayerInfo> _blocked;

        public PagedList<BlockedPlayerInfo> Blocked => _blocked;

        public BlockedPlayersPageViewModel()
        {
            _blocked = new PagedList<BlockedPlayerInfo>((cursor, token) =>
                FriendApi.ListBlockedAsync(cursor, sort: _sort.Value, cancellationToken: token));
            Disposables.Add(_sort);
            Disposables.Add(_blocked);
            ShowSort();
        }

        protected override SortChoice CurrentSort => _sort;

        protected override UniTask ReloadForSortAsync() => RefreshAsync();

        public override void OnPageShown() => RefreshAsync().Forget();

        public async UniTask RefreshAsync() => await LoadAsync(token => _blocked.ReloadAsync(token));

        public void LoadMore()
        {
            if (_blocked.CanLoadMore)
                LoadMoreAsync(_blocked).Forget();
        }

        public async UniTask UnblockAsync(BlockedPlayerInfo player)
        {
            if (await RunAsync(token => FriendApi.UnblockAsync(player.PlayerId, token)))
                _blocked.RemoveAll(item => item.PlayerId == player.PlayerId);
        }

        public static string DisplayName(BlockedPlayerInfo player) =>
            string.IsNullOrEmpty(player.Name) ? player.PlayerId : player.Name;
    }
}
