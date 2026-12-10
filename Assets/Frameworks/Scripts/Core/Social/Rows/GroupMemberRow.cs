using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A group member: make admin/member, make owner and remove, shown by the viewer's role.
    public class GroupMemberRow : ListRow
    {
        [SerializeField] private Button roleButton;
        [SerializeField] private Button ownerButton;
        [SerializeField] private Button removeButton;

        public Button RoleButton => roleButton;
        public Button OwnerButton => ownerButton;
        public Button RemoveButton => removeButton;
    }
}
