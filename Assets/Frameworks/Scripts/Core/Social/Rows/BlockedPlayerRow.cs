using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // A blocked player, with "Unblock".
    public class BlockedPlayerRow : ListRow
    {
        [SerializeField] private Button unblockButton;

        public Button UnblockButton => unblockButton;
    }
}
