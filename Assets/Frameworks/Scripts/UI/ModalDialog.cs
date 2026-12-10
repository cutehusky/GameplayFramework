using System;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    // A form shown as a dialog over its page: a dimmed backdrop and a centred panel. The page keeps its own
    // inputs and action buttons inside the panel; this only opens and closes it. Tapping the backdrop, the ×
    // button or Cancel calls the close action the page binds.
    public class ModalDialog : MonoBehaviour
    {
        [SerializeField] private Button backdrop;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button cancelButton;
        [SerializeField] private TMP_Text titleLabel;

        public void Bind(Action close, Component owner)
        {
            foreach (var button in new[] { backdrop, closeButton, cancelButton })
                if (button != null)
                    button.OnClickAsObservable().Subscribe(_ => close()).AddTo(owner);
        }

        public void SetOpen(bool open)
        {
            gameObject.SetActive(open);
            if (open)
                transform.SetAsLastSibling();
        }

        public void SetTitle(string title)
        {
            if (titleLabel != null)
                titleLabel.text = title;
        }
    }
}
