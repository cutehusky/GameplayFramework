using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group invitation: view/accept/decline in the inbox, withdraw on the group page.
    public class GroupInvitationRow : ListRow
    {
        [SerializeField] private Button viewButton;
        [SerializeField] private Button acceptButton;
        [SerializeField] private Button declineButton;
        [SerializeField] private Button withdrawButton;

        public Button ViewButton => viewButton;
        public Button AcceptButton => acceptButton;
        public Button DeclineButton => declineButton;
        public Button WithdrawButton => withdrawButton;
    }
}
