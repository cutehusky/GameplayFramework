using Cysharp.Threading.Tasks;
using Frameworks.Scripts.UI;
using Nobi.UiRoundedCorners;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static UnityEngine.Object;

namespace Frameworks.Scripts.Core.Chat
{
    // Owned by the page, not a pooled row. The input and buttons are cloned before the composer is bound.
    internal sealed class ReportMessageDialog
    {
        private readonly ChatRoomPageViewModel _model;
        private readonly RectTransform _root;
        private readonly TMP_Text _title;
        private readonly TMP_Text _preview;
        private readonly TMP_Text _count;
        private readonly TMP_InputField _reason;
        private readonly Button _cancel;
        private readonly Button _submit;
        private ChatMessageInfo _message;
        private bool _sending;

        public ReportMessageDialog(Transform page, TMP_InputField input, Button primary, Button secondary,
            ChatRoomPageViewModel model)
        {
            _model = model;
            _root = Part("Report message", page);
            _root.gameObject.SetActive(false);
            _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.sizeDelta = Vector2.zero;

            var backdrop = Part("Backdrop", _root);
            backdrop.anchorMin = Vector2.zero;
            backdrop.anchorMax = Vector2.one;
            backdrop.sizeDelta = Vector2.zero;
            backdrop.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            backdrop.gameObject.AddComponent<Image>().color = new Color32(0, 0, 0, 170);
            backdrop.gameObject.AddComponent<Button>().onClick.AddListener(Close);

            var center = _root.gameObject.AddComponent<HorizontalLayoutGroup>();
            center.childAlignment = TextAnchor.MiddleCenter;
            center.childForceExpandHeight = center.childForceExpandWidth = false;
            center.padding = new RectOffset(12, 12, 12, 12);
            var panel = Part("Panel", _root);
            panel.gameObject.AddComponent<Image>().color = new Color32(43, 45, 49, 255);
            panel.gameObject.AddComponent<ImageWithIndependentRoundedCorners>().r = Vector4.one * 14;
            var size = panel.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.minHeight = 0;
            size.flexibleWidth = size.flexibleHeight = 0;
            size.preferredWidth = 460;
            size.preferredHeight = 328;
            var layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(22, 22, 20, 20);
            layout.spacing = 10;
            layout.childForceExpandHeight = false;

            TMP_Text Label(string name, int fontSize, int height)
            {
                var label = Part(name, panel).gameObject.AddComponent<TextMeshProUGUI>();
                label.font = input.textComponent.font;
                label.fontSize = fontSize;
                label.color = new Color32(200, 203, 211, 255);
                label.richText = false;
                label.raycastTarget = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
                return label;
            }

            _title = Label("Title", 22, 30);
            _title.color = Color.white;
            _title.fontStyle = FontStyles.Bold;
            _preview = Label("Message preview", 15, 42);
            _reason = Instantiate(input, panel);
            _reason.name = "Report reason";
            _reason.lineType = TMP_InputField.LineType.MultiLineNewline;
            _reason.characterLimit = ChatApi.ReportReasonMaxLength;
            _reason.richText = false;
            _reason.textComponent.richText = false;
            _reason.textComponent.alignment = TextAlignmentOptions.TopLeft;
            _reason.textComponent.textWrappingMode = TextWrappingModes.Normal;
            if (_reason.placeholder is TMP_Text placeholder)
            {
                placeholder.text = "Why are you reporting this message?";
                placeholder.alignment = TextAlignmentOptions.TopLeft;
                placeholder.textWrappingMode = TextWrappingModes.Normal;
            }
            var fieldSize = _reason.GetComponent<LayoutElement>();
            fieldSize.preferredHeight = 110;
            fieldSize.flexibleHeight = 1;
            _count = Label("Character count", 13, 18);
            _count.alignment = TextAlignmentOptions.MidlineRight;

            var actions = Part("Actions", panel);
            var buttons = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
            buttons.spacing = 8;
            buttons.childAlignment = TextAnchor.MiddleRight;
            buttons.childForceExpandWidth = false;
            actions.gameObject.AddComponent<LayoutElement>().preferredHeight = 40;
            _cancel = Instantiate(secondary, actions);
            _cancel.onClick.AddListener(Close);
            _submit = Instantiate(primary, actions);
            _submit.SetText("Submit report");
            _submit.onClick.AddListener(() => SubmitAsync().Forget());
            _reason.onValueChanged.AddListener(_ => UpdateForm());
        }

        private static RectTransform Part(string name, Transform parent)
        {
            var part = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            part.transform.SetParent(parent, false);
            return (RectTransform)part.transform;
        }

        public void Open(ChatMessageInfo message)
        {
            if (_sending)
                return;
            _message = message;
            _title.text = "Report message";
            _preview.text = ChatRoomPageViewModel.PreviewText(message);
            _cancel.SetText("Cancel");
            _reason.SetTextWithoutNotify(string.Empty);
            _reason.gameObject.SetActive(true);
            _count.gameObject.SetActive(true);
            _submit.gameObject.SetActive(true);
            _root.SetAsLastSibling();
            _root.gameObject.SetActive(true);
            UpdateForm();
            _reason.ActivateInputField();
        }

        private void UpdateForm()
        {
            _count.text = $"{_reason.text.Length} / {ChatApi.ReportReasonMaxLength}";
            _submit.interactable = !_sending && !string.IsNullOrWhiteSpace(_reason.text);
            _cancel.interactable = _reason.interactable = !_sending;
        }

        private async UniTask SubmitAsync()
        {
            if (_sending || _message == null || !_submit.interactable)
                return;
            _sending = true;
            UpdateForm();
            var success = await _model.ReportMessageAsync(_message, _reason.text);
            if (_root == null)
                return;
            _sending = false;
            UpdateForm();
            if (!success)
                return;
            _message = null;
            _title.text = "Report submitted";
            _preview.text = "Thank you. Your report was received.";
            _reason.gameObject.SetActive(false);
            _count.gameObject.SetActive(false);
            _submit.gameObject.SetActive(false);
            _cancel.SetText("Done");
        }

        private void Close()
        {
            if (_sending)
                return;
            _message = null;
            _root.gameObject.SetActive(false);
            _reason.SetTextWithoutNotify(string.Empty);
        }
    }
}
