using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A player in search results: tapping the row opens their profile; "Chat" opens a direct chat; "Add friend"
    // sends a friend request.
    public class PlayerSearchRow : ListRow
    {
        [SerializeField] private Button rowButton;
        [Tooltip("Optional: opens the direct chat with the player.")]
        [SerializeField] private Button chatButton;
        [SerializeField] private Button addFriendButton;

        public Button RowButton => rowButton;
        public Button ChatButton => chatButton;
        public Button AddFriendButton => addFriendButton;
    }
}
