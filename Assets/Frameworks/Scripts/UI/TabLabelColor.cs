using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    // Keeps a tab's label colour in step with whether the tab can be clicked. A Button tints only its own
    // graphic, so without this the label keeps its enabled colour on the disabled fill. Added by
    // UIUtil.SetTabSelected.
    [DisallowMultipleComponent]
    public sealed class TabLabelColor : MonoBehaviour
    {
        private Selectable _selectable;
        private TMP_Text _label;
        private Color _enabledColor;
        private Color _disabledColor;
        private bool? _shownEnabled;

        public void Set(TMP_Text label, Color enabledColor, Color disabledColor)
        {
            _label = label;
            _enabledColor = enabledColor;
            _disabledColor = disabledColor;
            _shownEnabled = null;
            Apply();
        }

        private void Awake() => _selectable = GetComponent<Selectable>();

        private void OnEnable() => _shownEnabled = null;

        // Selectable raises no event when interactable changes, so check once a frame (a bool comparison).
        private void LateUpdate() => Apply();

        private void Apply()
        {
            if (_label == null)
                return;
            if (_selectable == null)
                _selectable = GetComponent<Selectable>();
            var enabled = _selectable == null || _selectable.IsInteractable();
            if (_shownEnabled == enabled)
                return;
            _shownEnabled = enabled;
            _label.color = enabled ? _enabledColor : _disabledColor;
        }
    }
}
