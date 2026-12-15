using System;
using Frameworks.Scripts.Core.UI;
using Nobi.UiRoundedCorners;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // The collapsed control leaves the page interactive. Expand it for a shortcut to the latest unread room.
    internal sealed class ChatNotificationToggle : IDisposable
    {
        private readonly RectTransform _root;
        private readonly Toggle _toggle;
        private readonly TMP_Text _count;
        private readonly GameObject _panel;
        private readonly TMP_Text _sender;
        private readonly TMP_Text _preview;
        private string _roomId;

        internal ChatNotificationToggle(RectTransform overlays)
        {
            _root = Part(overlays, "Unread chats", 0, 196, 38);
            _root.SetAsFirstSibling();
            var pill = Surface(_root, new Color32(76, 86, 209, 255), 19);
            _toggle = _root.gameObject.AddComponent<Toggle>();
            _toggle.targetGraphic = pill;
            _toggle.transition = Selectable.Transition.None;
            _count = Label(_root, 0, 184, 38, 17, true);

            var panel = Part(_root, "Latest unread", 44, 320, 116);
            _panel = panel.gameObject;
            Surface(panel, new Color32(30, 35, 48, 255), 14);
            var open = _panel.AddComponent<Button>();
            open.onClick.AddListener(() =>
            {
                _toggle.isOn = false;
                ChatRoomPage.Show(_roomId);
            });
            _sender = Label(panel, 8, 288, 26, 18, true);
            _sender.color = new Color32(137, 228, 203, 255);
            _preview = Label(panel, 36, 288, 27, 16, false);
            var all = Part(panel, "All chats", 70, 296, 36);
            Surface(all, new Color32(53, 61, 82, 255), 9);
            Label(all, 0, 288, 36, 16, true).text = "All chats";
            all.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                _toggle.isOn = false;
                var ui = UIManager.Instance;
                if (ui.GetTopPage()?.GetComponent<ChatsPage>() == null)
                    ui.ShowPage<ChatsPage>();
            });
            _panel.SetActive(false);
            _toggle.onValueChanged.AddListener(_panel.SetActive);
        }

        internal void Show(int count, ChatMessageInfo latest)
        {
            _roomId = latest.RoomId;
            _count.text = count == 1 ? "1 unread chat" : $"{count} unread chats";
            _sender.text = latest.SenderName ?? "New message";
            _preview.text = (latest.Content ?? "").Replace('\n', ' ').Replace('\r', ' ');
            var canvas = _root.GetComponentInParent<Canvas>(true).rootCanvas;
            var inset = (Screen.height - Screen.safeArea.yMax) / canvas.scaleFactor;
            _root.anchoredPosition = new Vector2(0, -inset - 8);
            _root.gameObject.SetActive(true);
        }

        internal void Hide()
        {
            _toggle.isOn = false;
            _root.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            if (_root != null)
                UnityEngine.Object.Destroy(_root.gameObject);
        }

        private static RectTransform Part(RectTransform parent, string name, float top, float width, float height)
        {
            var part = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)part.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(0, -top);
            return rect;
        }

        private static Image Surface(RectTransform rect, Color color, float radius)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            rect.gameObject.AddComponent<ImageWithIndependentRoundedCorners>().r = Vector4.one * radius;
            return image;
        }

        private static TMP_Text Label(RectTransform parent, float top, float width, float height, int size, bool bold)
        {
            var label = Part(parent, "Label", top, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.raycastTarget = false;
            label.richText = false;
            label.fontSize = size;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }
    }
}
