using System;
using Frameworks.Scripts.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A card in a social list: an avatar initial, a rich-text title and a muted detail line, plus action buttons.
    // Callers escape player-written text (UIUtil.EscapeRichText) before passing it in.
    public class ListRow : MonoBehaviour
    {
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
