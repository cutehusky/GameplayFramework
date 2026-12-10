using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A friend request: accept/reject when received, cancel when sent.
    public class FriendRequestRow : ListRow
    {
        [SerializeField] private Button acceptButton;
        [SerializeField] private Button rejectButton;
        [SerializeField] private Button cancelButton;

        public Button AcceptButton => acceptButton;
        public Button RejectButton => rejectButton;
        public Button CancelButton => cancelButton;
    }
}
