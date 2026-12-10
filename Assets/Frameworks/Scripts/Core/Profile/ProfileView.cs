using Frameworks.Scripts.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Profile
{
    // Shows a player's avatar on their profile background (used by the profile page and the Home header).
    public sealed class ProfileView : MonoBehaviour
    {
        [SerializeField] private PlayerAppearanceCatalog catalog;
        [SerializeField] private Image avatarImage;
        [SerializeField] private Image backgroundImage;
        // Shown in the avatar circle while the profile is loading.
        [SerializeField] private TMP_Text initialLabel;

        public PlayerAppearanceCatalog Catalog => catalog;

        public void Show(string name, string avatarId, string backgroundId)
        {
            var avatar = string.IsNullOrEmpty(avatarId) ? null : catalog.Avatar(avatarId);
            avatarImage.sprite = avatar?.sprite;
            avatarImage.enabled = avatar?.sprite != null;
            if (initialLabel != null)
            {
                initialLabel.text = UIUtil.Initial(name);
                initialLabel.gameObject.SetActive(!avatarImage.enabled);
            }
            if (backgroundImage != null)
            {
                var background = string.IsNullOrEmpty(backgroundId) ? null : catalog.Background(backgroundId);
                backgroundImage.sprite = background?.sprite;
                backgroundImage.enabled = background?.sprite != null;
            }
        }
    }
}
