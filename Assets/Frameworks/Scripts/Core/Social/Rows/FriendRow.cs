using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A friend: chat, edit note, remove and block.
    public class FriendRow : ListRow
    {
        [Tooltip("Optional: opens the direct chat with the friend.")]
        [SerializeField] private Button chatButton;
        [SerializeField] private Button noteButton;
        [SerializeField] private Button removeButton;
        [SerializeField] private Button blockButton;

        public Button ChatButton => chatButton;
        public Button NoteButton => noteButton;
        public Button RemoveButton => removeButton;
        public Button BlockButton => blockButton;
    }
}
