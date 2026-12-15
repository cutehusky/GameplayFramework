using System;
using System.Globalization;
using System.Linq;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.UI;
using TMPro;
using UnityEngine.EventSystems;
using Nobi.UiRoundedCorners;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Chat
{
    // A chat message: sender and time, then the text; the player's own messages get Edit and Delete.
    public class ChatMessageRow : ListRow, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Button editButton;
        [SerializeField] private Button deleteButton;

        [SerializeField] private PlayerAppearanceCatalog catalog;
        private Image _portrait;
        private TMP_Text _initial;
        private Button _nameButton;
        private Button _noticeButton;
        private HorizontalLayoutGroup _row;
        private Image _highlight;
        private TMP_Text _title;
        private RectTransform _trigger;
        private GameObject _popup;
        private string _menuPlayerId;
        private bool _hovered;
        private bool _hasActions;
        private const int DividerHeight = 48;
        private RectTransform _divider;
        private TMP_Text _dateLabel;
        private TMP_Text _replyLabel;
        private TMP_Text _reactionLabel;
        private PlayerReaction[] _reactions;
        private Action<string, bool> _changeReaction;
        private static readonly string[] QuickReactions = { "👍", "❤️", "😂" };

        // The project's text font may not contain emoji glyphs.
        private string ReactionName(string emoji)
        {
            if (_title.font.HasCharacter(char.ConvertToUtf32(emoji, 0)))
                return emoji;
            return emoji switch
            {
                "👍" => "Like", "❤️" => "Love", "😂" => "Laugh",
                _ => $"U+{char.ConvertToUtf32(emoji, 0):X}"
            };
        }

        public void SetReactions(PlayerReaction[] reactions, Action<string, bool> change)
        {
            _reactions = reactions;
            _changeReaction = reactions == null ? null : change;
            if (reactions is { Length: > 0 } && _reactionLabel == null)
                _reactionLabel = CreatePreview(_title.transform.parent, _title);
            if (_reactionLabel == null)
                return;
            _reactionLabel.gameObject.SetActive(reactions is { Length: > 0 });
            if (reactions is not { Length: > 0 })
                return;
            _reactionLabel.text = string.Join("     ", reactions.GroupBy(r => r.Reaction).Select(group =>
                $"{ReactionName(group.Key)}  {group.Count()}{(group.Any(ChatRoomPageViewModel.IsMyReaction) ? " (you)" : "")}"));
        }

        public static TMP_Text CreatePreview(Transform parent, TMP_Text source)
        {
            var preview = CreatePart("Reply preview", parent).AddComponent<TextMeshProUGUI>();
            preview.font = source.font;
            preview.fontSize = 14;
            preview.color = new Color32(181, 186, 193, 255);
            preview.richText = false;
            preview.textWrappingMode = TextWrappingModes.NoWrap;
            preview.overflowMode = TextOverflowModes.Ellipsis;
            preview.alignment = TextAlignmentOptions.MidlineLeft;
            preview.raycastTarget = false;
            var size = preview.gameObject.AddComponent<LayoutElement>();
            size.preferredHeight = 22;
            size.minWidth = 0;
            return preview;
        }

        public void SetReplyPreview(string preview)
        {
            if (preview != null && _replyLabel == null)
            {
                _replyLabel = CreatePreview(_title.transform.parent, _title);
                _replyLabel.transform.SetAsFirstSibling();
            }
            if (_replyLabel == null)
                return;
            _replyLabel.gameObject.SetActive(preview != null);
            _replyLabel.text = preview ?? string.Empty;
        }

        private void Awake()
        {
            // The list measures the full row, including the wrapped message height.
            _row = GetComponent<HorizontalLayoutGroup>();
            GetComponent<LayoutElement>().minHeight = -1;
            // The parent layout controls both axes. Fitters would undo the width limit.
            foreach (var fitter in GetComponentsInChildren<ContentSizeFitter>(true))
                fitter.enabled = false;
            _highlight = GetComponent<Image>();
            _highlight.sprite = null;
            _highlight.color = Color.clear;
            var avatar = transform.Find("Avatar");
            var text = transform.Find("Text");
            _title = text.Find("Title").GetComponent<TMP_Text>();
            var detail = text.Find("Detail").GetComponent<TMP_Text>();
            _title.alignment = detail.alignment = TextAlignmentOptions.TopLeft;
            _nameButton = MakeClickable(_title);
            _noticeButton = MakeClickable(detail);
            _initial = avatar.GetComponentInChildren<TMP_Text>(true);
            _portrait = CreatePart("Portrait", avatar).AddComponent<Image>();
            _portrait.raycastTarget = false;
            _portrait.preserveAspect = true;
            _portrait.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            _portrait.rectTransform.anchorMin = Vector2.zero;
            _portrait.rectTransform.anchorMax = Vector2.one;
            _portrait.rectTransform.sizeDelta = Vector2.zero;
            // Only the available area takes 80%. Its child stops at its natural width.
            var area = CreatePart("Bubble area", transform);
            var size = area.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0;
            size.flexibleWidth = 4;
            var bubbleArea = area.AddComponent<HorizontalLayoutGroup>();
            bubbleArea.childAlignment = TextAnchor.UpperLeft;
            bubbleArea.childForceExpandWidth = bubbleArea.childForceExpandHeight = false;
            var bubble = CreatePart("Bubble", area.transform);
            var content = bubble.AddComponent<HorizontalLayoutGroup>();
            content.padding = new RectOffset(12, 12, 6, 6);
            content.spacing = 12;
            content.childForceExpandWidth = content.childForceExpandHeight = false;
            avatar.SetParent(bubble.transform, false);
            text.SetParent(bubble.transform, false);
            // The shared row prefab normally stretches the text column to fill the card.
            var textSize = text.GetComponent<LayoutElement>();
            textSize.preferredWidth = -1;
            textSize.flexibleWidth = 0;

            _row.padding = new RectOffset();
            _row.spacing = 0;
            var spacer = CreatePart("Spacer", transform);
            var spacerSize = spacer.AddComponent<LayoutElement>();
            spacerSize.flexibleWidth = spacerSize.flexibleHeight = 1;

            // Reuse the prefab's button styling for the trigger and menu entries.
            deleteButton.gameObject.SetActive(false);
            deleteButton.transform.SetParent(spacer.transform, false);
            _trigger = (RectTransform)editButton.transform;
            _trigger.SetParent(bubble.transform, false);
            editButton.GetComponent<LayoutElement>().ignoreLayout = true;
            _trigger.name = "More";
            _trigger.anchorMin = _trigger.anchorMax = Vector2.one;
            _trigger.pivot = Vector2.up;
            _trigger.anchoredPosition = new Vector2(6, -4);
            _trigger.sizeDelta = new Vector2(36, 32);
            editButton.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset();
            editButton.SetText("•••");
            editButton.GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.Center;
            editButton.gameObject.SetActive(false);
        }

        private static Button MakeClickable(TMP_Text label)
        {
            var button = label.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = label;
            return button;
        }

        private static GameObject CreatePart(string name, Transform parent)
        {
            var part = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            part.transform.SetParent(parent, false);
            return part;
        }

        public void SetDateDivider(DateTime? day)
        {
            if (day.HasValue && _divider == null)
                CreateDateDivider();
            if (_divider == null)
                return;

            // Reserve height on the row so pagination and recycling still count messages only.
            _divider.gameObject.SetActive(day.HasValue);
            _row.padding = new RectOffset(0, 0, day.HasValue ? DividerHeight : 0, 0);
            if (day.HasValue)
                _dateLabel.text = day.Value.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        }

        private void CreateDateDivider()
        {
            var divider = CreatePart("Day divider", transform);
            divider.AddComponent<LayoutElement>().ignoreLayout = true;
            _divider = (RectTransform)divider.transform;
            _divider.anchorMin = Vector2.up;
            _divider.anchorMax = Vector2.one;
            _divider.pivot = new Vector2(.5f, 1);
            _divider.sizeDelta = new Vector2(0, DividerHeight);
            var layout = divider.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            layout.spacing = 8;

            AddRule();
            _dateLabel = CreatePart("Date", _divider).AddComponent<TextMeshProUGUI>();
            _dateLabel.font = _title.font;
            _dateLabel.fontSize = 14;
            _dateLabel.fontStyle = FontStyles.Bold;
            _dateLabel.color = new Color32(148, 149, 156, 255);
            _dateLabel.alignment = TextAlignmentOptions.Center;
            _dateLabel.raycastTarget = false;
            AddRule();

            void AddRule()
            {
                var line = CreatePart("Rule", _divider);
                var image = line.AddComponent<Image>();
                image.color = new Color32(255, 255, 255, 20);
                image.raycastTarget = false;
                var size = line.AddComponent<LayoutElement>();
                size.flexibleWidth = 1;
                size.preferredHeight = 1;
            }
        }

        public void SetSender(bool mine, string copyText, Action profile, Action reply, Action edit, Action delete, Action report)
        {
            if (_menuPlayerId == null)
                CloseMenu();
            _hasActions = !string.IsNullOrEmpty(copyText) || profile != null || reply != null || edit != null || delete != null || report != null;
            editButton.onClick.AddListener(() => OpenMenu(copyText, profile, reply, edit, delete, report));
            UpdateTrigger();
            _title.color = mine ? new Color32(164, 174, 255, 255) : new Color32(108, 221, 190, 255);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            UpdateTrigger();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            UpdateTrigger();
        }

        private void UpdateTrigger()
        {
            var active = _hovered || _popup != null;
            _highlight.color = active ? new Color32(0, 0, 0, 22) : Color.clear;
            editButton.gameObject.SetActive(_hasActions && active);
        }

        private void OnDisable()
        {
            _hovered = false;
            CloseMenu();
        }

        private void CloseMenu()
        {
            _menuPlayerId = null;
            if (_popup != null)
            {
                _popup.SetActive(false);
                Destroy(_popup);
                _popup = null;
            }
            UpdateTrigger();
        }

        private void OpenMenu(string copyText, Action profile, Action reply, Action edit, Action delete, Action report)
        {
            if (_popup != null)
            {
                CloseMenu();
                return;
            }

            var panel = CreateMenu();
            if (_changeReaction != null && _reactions != null)
            {
                foreach (var emoji in QuickReactions)
                {
                    var mine = _reactions.Any(r => r.Reaction == emoji && ChatRoomPageViewModel.IsMyReaction(r));
                    AddItem(panel, (mine ? "Remove " : "Add ") + ReactionName(emoji), () => _changeReaction(emoji, !mine));
                }
            }
            if (reply != null)
                AddItem(panel, "Reply", reply);
            if (!string.IsNullOrEmpty(copyText))
                AddItem(panel, "Copy", () => GUIUtility.systemCopyBuffer = copyText);
            if (profile != null)
                AddItem(panel, "View profile", profile);
            if (edit != null)
                AddItem(panel, "Edit", edit);
            if (delete != null)
            {
                var remove = AddItem(panel, "Delete", null);
                remove.GetComponentInChildren<TMP_Text>().color = new Color32(255, 141, 141, 255);
                UIUtil.OnConfirmedClick(remove, () => { CloseMenu(); delete(); }, remove, "Tap again");
            }

            if (report != null)
                AddItem(panel, "Report message", report).GetComponentInChildren<TMP_Text>().color = new Color32(255, 141, 141, 255);

            PositionMenu(panel, _trigger);
        }

        public void SetPlayer(string playerId, string avatarId, bool notice, Action profile, Action direct, Action addFriend, Action block)
        {
            if (_menuPlayerId != null && _menuPlayerId != playerId)
                CloseMenu();
            _portrait.sprite = catalog != null && !string.IsNullOrEmpty(avatarId) ? catalog.Avatar(avatarId)?.sprite : null;
            _portrait.enabled = _portrait.sprite != null;
            _initial.gameObject.SetActive(!_portrait.enabled);
            _nameButton.targetGraphic.raycastTarget = profile != null;
            _noticeButton.targetGraphic.raycastTarget = profile != null && notice;
            if (profile == null)
                return;

            OnAvatarClick(() => ShowPlayerMenu((RectTransform)_portrait.transform.parent));
            _nameButton.onClick.AddListener(() => ShowPlayerMenu(_title.rectTransform));
            if (notice)
                _noticeButton.onClick.AddListener(() => ShowPlayerMenu((RectTransform)_noticeButton.transform));

            void ShowPlayerMenu(RectTransform anchor)
            {
                CloseMenu();
                _menuPlayerId = playerId;
                var panel = CreateMenu();
                AddItem(panel, "Open profile", profile);
                if (direct != null)
                    AddItem(panel, "Direct message", direct);
                if (addFriend != null)
                    AddItem(panel, "Add friend", addFriend);
                if (block != null)
                {
                    var button = AddItem(panel, "Block", null);
                    button.GetComponentInChildren<TMP_Text>().color = new Color32(255, 141, 141, 255);
                    UIUtil.OnConfirmedClick(button, () => { CloseMenu(); block(); }, button, "Tap again");
                }
                PositionMenu(panel, anchor);
            }
        }

        private GameObject CreateMenu()
        {
            // Render outside the flipped, masked scroll view. A click elsewhere dismisses the menu.
            var canvas = (RectTransform)GetComponentInParent<Canvas>().rootCanvas.transform;
            _popup = CreatePart("Dismiss message menu", canvas);
            var overlay = (RectTransform)_popup.transform;
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.sizeDelta = Vector2.zero;
            _popup.AddComponent<Image>().color = Color.clear;
            _popup.AddComponent<Button>().onClick.AddListener(CloseMenu);

            var panel = CreatePart("Message menu", overlay);
            panel.AddComponent<Image>().color = new Color32(30, 35, 48, 255);
            panel.AddComponent<ImageWithIndependentRoundedCorners>().r = Vector4.one * 12;
            var layout = panel.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(5, 5, 5, 5);
            layout.spacing = 2;

            return panel;
        }

        private Button AddItem(GameObject panel, string label, Action action)
        {
            var item = Instantiate(deleteButton, panel.transform);
            item.name = label;
            item.SetText(label);
            item.GetComponentInChildren<TMP_Text>(true).alignment = TextAlignmentOptions.MidlineLeft;
            if (action != null)
                item.onClick.AddListener(() => { CloseMenu(); action(); });
            item.gameObject.SetActive(true);
            return item;
        }

        private static void PositionMenu(GameObject panel, RectTransform anchor)
        {
            var overlay = (RectTransform)panel.transform.parent;
            var rect = (RectTransform)panel.transform;
            var bounds = overlay.rect;
            var point = overlay.InverseTransformPoint(anchor.TransformPoint(anchor.rect.center));
            var width = Mathf.Min(184, bounds.width);
            var height = 8 + panel.transform.childCount * 36;
            rect.sizeDelta = new Vector2(width, height);
            rect.pivot = Vector2.up;
            var x = point.x - width;
            var y = point.y - 20;
            if (y - height < bounds.yMin)
                y = point.y + 20 + height;
            rect.anchoredPosition = new Vector2(Mathf.Clamp(x, bounds.xMin, bounds.xMax - width),
                Mathf.Clamp(y, bounds.yMin + height, bounds.yMax));
        }
    }
}
