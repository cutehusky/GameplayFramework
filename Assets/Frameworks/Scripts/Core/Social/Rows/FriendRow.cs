using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A friend: edit note, remove and block.
    public class FriendRow : ListRow
    {
        [SerializeField] private Button noteButton;
        [SerializeField] private Button removeButton;
        [SerializeField] private Button blockButton;

        public Button NoteButton => noteButton;
        public Button RemoveButton => removeButton;
        public Button BlockButton => blockButton;
    }
}
