using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    // Builds simple uGUI layouts in code, for pages that have no prefab (see UIManager.ShowPage<TPage>).
    // Everything is laid out with layout groups, so callers only set preferred sizes.
    public static class UIBuilder
    {
        public static readonly Color PageColor = new(0.11f, 0.12f, 0.15f, 1f);
        public static readonly Color RowColor = new(0.18f, 0.19f, 0.23f, 1f);
        public static readonly Color ButtonColor = new(0.27f, 0.45f, 0.85f, 1f);
        public static readonly Color DangerColor = new(0.75f, 0.27f, 0.27f, 1f);
        public static readonly Color SecondaryColor = new(0.35f, 0.37f, 0.42f, 1f);
        public static readonly Color TextColor = new(0.93f, 0.94f, 0.96f, 1f);
        public static readonly Color MutedTextColor = new(0.65f, 0.67f, 0.72f, 1f);

        private static readonly TMP_DefaultControls.Resources TmpResources = new();
        private static readonly DefaultControls.Resources UguiResources = new();

        // Opaque background and a vertical layout on the page root, so pages below are hidden.
        public static RectTransform SetUpPage(GameObject page, int padding = 32, float spacing = 16)
        {
            var image = page.AddComponent<Image>();
            image.color = PageColor;
            var layout = page.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return (RectTransform)page.transform;
        }

        public static RectTransform Row(Transform parent, float height, float spacing = 12, Color? background = null,
            int padding = 0)
        {
            var row = new GameObject("Row", typeof(RectTransform));
            row.layer = parent.gameObject.layer;
            row.transform.SetParent(parent, false);
            if (background is { } color)
                row.AddComponent<Image>().color = color;
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding / 2, padding / 2);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            Size(row, height: height);
            return (RectTransform)row.transform;
        }

        public static TMP_Text Label(Transform parent, string text, float fontSize = 24,
            FontStyles style = FontStyles.Normal, bool flexible = false, Color? color = null)
        {
            var go = TMP_DefaultControls.CreateText(TmpResources);
            go.name = "Label";
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var label = go.GetComponent<TMP_Text>();
            label.text = text;
            label.fontSize = fontSize;
            label.fontStyle = style;
            label.color = color ?? TextColor;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            Size(go, height: fontSize * 1.6f, flexibleWidth: flexible ? 1 : -1);
            return label;
        }

        public static Button Button(Transform parent, string text, float width = 180, float height = 48,
            Color? color = null)
        {
            var go = TMP_DefaultControls.CreateButton(TmpResources);
            go.name = text;
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color ?? ButtonColor;
            var label = go.GetComponentInChildren<TMP_Text>();
            label.text = text;
            label.fontSize = 20;
            label.color = TextColor;
            Size(go, width, height);
            return go.GetComponent<Button>();
        }

        public static TMP_InputField Input(Transform parent, string placeholder, float height = 48)
        {
            var go = TMP_DefaultControls.CreateInputField(TmpResources);
            go.name = "Input";
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var field = go.GetComponent<TMP_InputField>();
            field.textComponent.fontSize = 20;
            if (field.placeholder is TMP_Text placeholderText)
            {
                placeholderText.text = placeholder;
                placeholderText.fontSize = 20;
            }
            field.pointSize = 20;
            Size(go, height: height, flexibleWidth: 1);
            return field;
        }

        // A vertical scroll list that fills the remaining height; add rows to the returned content.
        public static RectTransform ScrollList(Transform parent, float spacing = 8)
        {
            var go = DefaultControls.CreateScrollView(UguiResources);
            go.name = "List";
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.15f);
            var scroll = go.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            if (scroll.horizontalScrollbar != null)
            {
                Object.Destroy(scroll.horizontalScrollbar.gameObject);
                scroll.horizontalScrollbar = null;
            }
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

            var content = scroll.content;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = new RectOffset(8, 8, 8, 8);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Size(go, flexibleHeight: 1);
            return content;
        }

        // For player-written text (names, messages, notes) placed in a rich-text label: a zero-width space
        // after each '<' stops TextMeshPro from reading it as a tag.
        public static string EscapeRichText(string text) => text?.Replace("<", "<\u200B") ?? string.Empty;

        // Destroys the list's rows except keep (typically its "empty" label).
        public static void ClearExcept(Transform content, GameObject keep)
        {
            for (var i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                if (child != keep)
                    Object.Destroy(child);
            }
        }

        public static void SetTabSelected(Button tab, bool selected) =>
            tab.GetComponent<Image>().color = selected ? ButtonColor : SecondaryColor;

        // For destructive actions: the first click asks for confirmation, a second click within 3 seconds runs it.
        public static void OnConfirmedClick(Button button, System.Action action, MonoBehaviour owner,
            string confirmText = "Tap again to confirm")
        {
            var label = button.GetComponentInChildren<TMP_Text>();
            var text = label.text;
            var armedUntil = 0f;
            button.onClick.AddListener(() =>
            {
                if (Time.unscaledTime <= armedUntil)
                {
                    armedUntil = 0f;
                    label.text = text;
                    action();
                    return;
                }
                armedUntil = Time.unscaledTime + 3f;
                label.text = confirmText;
                UniTask.Delay(3100, ignoreTimeScale: true,
                        cancellationToken: owner.destroyCancellationToken)
                    .ContinueWith(() =>
                    {
                        if (Time.unscaledTime > armedUntil && label != null)
                            label.text = text;
                    }).Forget();
            });
        }

        public static void Clear(Transform content)
        {
            for (var i = content.childCount - 1; i >= 0; i--)
                Object.Destroy(content.GetChild(i).gameObject);
        }

        public static void Size(GameObject go, float width = -1, float height = -1, float flexibleWidth = -1,
            float flexibleHeight = -1)
        {
            // Not "GetComponent() ?? AddComponent()": Unity's missing-component placeholder is not C# null.
            if (!go.TryGetComponent<LayoutElement>(out var element))
                element = go.AddComponent<LayoutElement>();
            if (width >= 0)
            {
                element.preferredWidth = width;
                element.minWidth = width;
            }
            if (height >= 0)
            {
                element.preferredHeight = height;
                element.minHeight = height;
            }
            element.flexibleWidth = flexibleWidth;
            element.flexibleHeight = flexibleHeight;
        }

        public static void Size(Component component, float width = -1, float height = -1, float flexibleWidth = -1,
            float flexibleHeight = -1) =>
            Size(component.gameObject, width, height, flexibleWidth, flexibleHeight);
    }
}
