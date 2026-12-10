using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group in My groups or search results: open, and request to join on search results.
    public class GroupRow : ListRow
    {
        [SerializeField] private Button openButton;
        [SerializeField] private Button joinButton;

        public Button OpenButton => openButton;
        public Button JoinButton => joinButton;
    }
}
