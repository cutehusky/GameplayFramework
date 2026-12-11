using Frameworks.Scripts.Core.Social;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // A chat message: sender and time, then the text; the player's own messages get Edit and Delete.
    public class ChatMessageRow : ListRow
    {
        [SerializeField] private Button editButton;
        [SerializeField] private Button deleteButton;

        public Button EditButton => editButton;
        public Button DeleteButton => deleteButton;
    }
}
