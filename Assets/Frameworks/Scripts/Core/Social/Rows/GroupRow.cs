using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group in My groups or search results: tapping the row opens it; "Chat" opens the group chat (members
    // only); search results also offer "Request to join".
    public class GroupRow : ListRow
    {
        [SerializeField] private Button rowButton;
        [Tooltip("Optional: opens the group chat; shown on groups the player is a member of.")]
        [SerializeField] private Button chatButton;
        [SerializeField] private Button joinButton;

        public Button RowButton => rowButton;
        public Button ChatButton => chatButton;
        public Button JoinButton => joinButton;
    }
}
