using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Profile
{
    // One choice in the avatar or background picker: a preview, a selection ring and a button.
    public sealed class AppearanceOption : MonoBehaviour
    {
        [SerializeField] private Image preview;
        [SerializeField] private Image selectionRing;
        [SerializeField] private Button button;

        public Button Button => button;
        public string Id { get; private set; }

        public void Set(PlayerAppearanceCatalog.Entry entry, string id)
        {
            Id = id;
            preview.sprite = entry?.sprite;
            selectionRing.color = entry?.accent ?? Color.white;
        }

        public void SetSelected(bool selected) => selectionRing.enabled = selected;
    }
}
