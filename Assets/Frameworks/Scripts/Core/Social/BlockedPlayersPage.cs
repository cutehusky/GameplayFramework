using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/BlockedPlayersPage); opened from the Social page with
    // UIManager.ShowPage<BlockedPlayersPage>().
    public class BlockedPlayersPage : BackendPage<BlockedPlayersPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private BlockedPlayerRow rowPrefab;

        protected override void BindPage()
        {
            ViewModel.Blocked.Items.Subscribe(_ => Render()).AddTo(this);
            ViewModel.Blocked.IsLoadingMore.Subscribe(list.SetLoadingMore).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                list.RefreshVisible();
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
        }

        private void Render()
        {
            SetEmpty(emptyLabel, ViewModel.Blocked.Items.CurrentValue.Count == 0);
            list.Present(rowPrefab, ViewModel.Blocked, (row, player) =>
            {
                row.BeginBind();
                var name = BlockedPlayersPageViewModel.DisplayName(player);
                var since = DateTimeOffset.FromUnixTimeMilliseconds(player.BlockedAt).LocalDateTime;
                row.SetContent(name, UIUtil.EscapeRichText(name), $"{player.PlayerId} · blocked {since:g}");
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.OnAvatarClick(() => ViewModel.OpenProfile(player.PlayerId));
                // A reused row may still show the confirmation text of the item it showed before.
                row.UnblockButton.SetText("Unblock");
                UIUtil.OnConfirmedClick(row.UnblockButton, () => ViewModel.UnblockAsync(player).Forget(), row,
                    "Tap again to unblock");
            });
        }
    }
}
