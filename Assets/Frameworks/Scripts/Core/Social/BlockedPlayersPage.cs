using System;
using System.Collections.Generic;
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
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private BlockedPlayerRow rowPrefab;

        private readonly List<ListRow> _rows = new();

        protected override void BindPage()
        {
            ViewModel.Blocked.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
        }

        private void Render(IReadOnlyList<BlockedPlayerInfo> blocked)
        {
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            SetEmpty(emptyLabel, blocked.Count == 0);

            foreach (var player in blocked)
            {
                var row = Instantiate(rowPrefab, listContent);
                var name = BlockedPlayersPageViewModel.DisplayName(player);
                var since = DateTimeOffset.FromUnixTimeMilliseconds(player.BlockedAt).LocalDateTime;
                row.SetContent(name, UIUtil.EscapeRichText(name), $"{player.PlayerId} · blocked {since:g}");
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
                _rows.Add(row);

                var item = player;
                row.OnAvatarClick(() => ViewModel.OpenProfile(item.PlayerId));
                UIUtil.OnConfirmedClick(row.UnblockButton, () => ViewModel.UnblockAsync(item).Forget(), row,
                    "Tap again to unblock");
            }
        }
    }
}
