using System;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A card in a social list: an avatar initial, a rich-text title and a muted detail line, plus action buttons.
    // Callers escape player-written text (UIUtil.EscapeRichText) before passing it in.
    // Rows live in a PagedListView, which reuses them for other items: call BeginBind before filling a row, and
    // add its subscriptions to Bindings (not to the row), so the previous item's listeners go away.
    public class ListRow : MonoBehaviour
    {
        private readonly CompositeDisposable _bindings = new();

        // Disposed by the next BeginBind and when the row is destroyed.
        public CompositeDisposable Bindings => _bindings;

        // Drops the listeners of the item the row showed before (subscriptions and runtime onClick listeners,
        // e.g. UIUtil.OnConfirmedClick); call before filling the row. Buttons a page shows for some items only
        // must be set active or inactive on every bind.
        public void BeginBind()
        {
            _bindings.Clear();
            foreach (var button in GetComponentsInChildren<Button>(true))
                button.onClick.RemoveAllListeners();
        }

        protected virtual void OnDestroy() => _bindings.Dispose();

        [SerializeField] private TMP_Text avatarLabel;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private TMP_Text detailLabel;
        // Optional: rows about a player make the avatar a button that opens their profile.
        [SerializeField] private Button avatarButton;

        public void SetContent(string avatarName, string title, string detail)
        {
            if (avatarLabel != null)
                avatarLabel.text = UIUtil.Initial(avatarName);
            titleLabel.text = title;
            detailLabel.text = detail;
            detailLabel.gameObject.SetActive(!string.IsNullOrEmpty(detail));
        }

        // Runs action when the avatar is tapped; does nothing on rows without an avatar button.
        public void OnAvatarClick(Action action)
        {
            if (avatarButton != null)
                avatarButton.onClick.AddListener(() => action());
        }

        public void SetInteractable(bool interactable)
        {
            foreach (var button in GetComponentsInChildren<Button>(true))
                button.interactable = interactable;
        }
    }
}
