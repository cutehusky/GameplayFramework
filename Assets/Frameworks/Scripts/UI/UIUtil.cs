using System;
using Cysharp.Threading.Tasks;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    // Small helpers shared by the prefab-based pages.
    public static class UIUtil
    {
        // Theme colours used at runtime (the prefabs carry the rest of the style).
        public static readonly Color AccentColor = new(1f, 0.741f, 0.455f, 1f);
        public static readonly Color AccentHoverColor = new(1f, 0.8f, 0.58f, 1f);
        public static readonly Color AccentPressedColor = new(0.9f, 0.64f, 0.36f, 1f);
        public static readonly Color AccentTextColor = new(0.125f, 0.086f, 0.055f, 1f);
        public static readonly Color TabIdleColor = new(0f, 0f, 0f, 0f);
        public static readonly Color TabIdleHoverColor = new(1f, 1f, 1f, 0.025f);
        public static readonly Color TabIdlePressedColor = new(1f, 1f, 1f, 0.012f);
        public static readonly Color TabIdleTextColor = new(0.72f, 0.75f, 0.82f, 1f);
        // Tabs while they can't be clicked (e.g. while the page loads): the selected one keeps a muted accent
        // fill its dark label stays readable on; idle labels fade.
        public static readonly Color AccentDisabledColor = new(0.66f, 0.5f, 0.32f, 1f);
        public static readonly Color AccentDisabledTextColor = new(0.125f, 0.086f, 0.055f, 0.8f);
        public static readonly Color TabIdleDisabledTextColor = new(0.72f, 0.75f, 0.82f, 0.4f);

        // For player-written text (names, messages, notes) placed in a rich-text label: a zero-width space
        // after each '<' stops TextMeshPro from reading it as a tag.
        public static string EscapeRichText(string text) => text?.Replace("<", "<​") ?? string.Empty;

        // The first letter or digit of a name, upper-cased, for avatar circles.
        public static string Initial(string name)
        {
            if (!string.IsNullOrEmpty(name))
                foreach (var c in name)
                    if (char.IsLetterOrDigit(c))
                        return char.ToUpperInvariant(c).ToString();
            return "?";
        }

        public static void SetText(this Button button, string text)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
                label.text = text;
        }

        // Two-way binding between an input field and a view-model property.
        public static void BindTo(this TMP_InputField field, ReactiveProperty<string> value, Component owner)
        {
            field.OnValueChangedAsObservable().Subscribe(text => value.Value = text).AddTo(owner);
            value.Subscribe(field.SetTextWithoutNotify).AddTo(owner);
        }

        // Shows text in a status label, hiding the label (or its container) when there is nothing to say.
        public static void BindStatus(this TMP_Text label, Observable<string> status, Component owner,
            GameObject container = null)
        {
            var target = container != null ? container : label.gameObject;
            status.Subscribe(text =>
            {
                label.text = text;
                target.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(owner);
        }

        // Destroys the list's rows except keep (typically its "empty" label).
        public static void ClearExcept(Transform content, GameObject keep)
        {
            for (var i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                if (child != keep)
                    UnityEngine.Object.Destroy(child);
            }
        }

        // Tabs are buttons in a segmented control: the selected one is filled with the accent colour.
        public static void SetTabSelected(Button tab, bool selected)
        {
            var colors = tab.colors;
            colors.normalColor = selected ? AccentColor : TabIdleColor;
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = selected ? AccentHoverColor : TabIdleHoverColor;
            colors.pressedColor = selected ? AccentPressedColor : TabIdlePressedColor;
            // The prefab's disabled tint is dark: on the accent fill it hid the label while the page loaded.
            colors.disabledColor = selected ? AccentDisabledColor : TabIdleColor;
            tab.colors = colors;
            var label = tab.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
                label.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            var labelColor = tab.GetComponent<TabLabelColor>();
            if (labelColor == null)
                labelColor = tab.gameObject.AddComponent<TabLabelColor>();
            labelColor.Set(label,
                selected ? AccentTextColor : TabIdleTextColor,
                selected ? AccentDisabledTextColor : TabIdleDisabledTextColor);
        }

        // For destructive actions: the first click asks for confirmation, a second click within 3 seconds runs it.
        public static void OnConfirmedClick(Button button, Action action, MonoBehaviour owner,
            string confirmText = "Tap again to confirm")
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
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
    }
}
