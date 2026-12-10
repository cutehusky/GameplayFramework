using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A join request: accept/reject on the group page, view/cancel in the inbox.
    public class GroupJoinRequestRow : ListRow
    {
        [SerializeField] private Button viewButton;
        [SerializeField] private Button acceptButton;
        [SerializeField] private Button rejectButton;
        [SerializeField] private Button cancelButton;

        public Button ViewButton => viewButton;
        public Button AcceptButton => acceptButton;
        public Button RejectButton => rejectButton;
        public Button CancelButton => cancelButton;
    }
}
