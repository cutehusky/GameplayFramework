using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A player in search results: tapping the row opens their profile; "Add friend" sends a friend request.
    public class PlayerSearchRow : ListRow
    {
        [SerializeField] private Button rowButton;
        [SerializeField] private Button addFriendButton;

        public Button RowButton => rowButton;
        public Button AddFriendButton => addFriendButton;
    }
}
