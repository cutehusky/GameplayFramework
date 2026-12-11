using Frameworks.Scripts.Core.Social;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // A chat in the chat list: its name and last message; tapping the row opens it.
    public class ChatRoomRow : ListRow
    {
        [SerializeField] private Button openButton;

        public Button OpenButton => openButton;
    }
}
