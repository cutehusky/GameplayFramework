using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    // The players the signed-in player has blocked, with unblocking.
    public class BlockedPlayersPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<IReadOnlyList<BlockedPlayerInfo>> _blocked =
            new(Array.Empty<BlockedPlayerInfo>());

        public ReadOnlyReactiveProperty<IReadOnlyList<BlockedPlayerInfo>> Blocked => _blocked;

        public BlockedPlayersPageViewModel()
        {
            Disposables.Add(_blocked);
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public async UniTask RefreshAsync() => await LoadAsync(async token =>
        {
            var blocked = await FriendApi.ListBlockedAsync(token);
            blocked.Sort((a, b) => b.BlockedAt.CompareTo(a.BlockedAt));
            _blocked.Value = blocked;
        });

        public async UniTask UnblockAsync(BlockedPlayerInfo player)
        {
            if (!await RunAsync(token => FriendApi.UnblockAsync(player.PlayerId, token)))
                return;
            var list = new List<BlockedPlayerInfo>(_blocked.Value);
            list.RemoveAll(item => item.PlayerId == player.PlayerId);
            _blocked.Value = list;
        }

        public static string DisplayName(BlockedPlayerInfo player) =>
            string.IsNullOrEmpty(player.Name) ? player.PlayerId : player.Name;
    }
}
