using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group in My groups or search results: tapping the row opens it; search results also offer
    // "Request to join".
    public class GroupRow : ListRow
    {
        [SerializeField] private Button rowButton;
        [SerializeField] private Button joinButton;

        public Button RowButton => rowButton;
        public Button JoinButton => joinButton;
    }
}
