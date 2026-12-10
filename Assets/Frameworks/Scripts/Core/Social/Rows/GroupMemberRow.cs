using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group member. "Manage" (shown when the viewer may change or remove this member) opens the member dialog.
    public class GroupMemberRow : ListRow
    {
        [SerializeField] private Button manageButton;

        public Button ManageButton => manageButton;
    }
}
