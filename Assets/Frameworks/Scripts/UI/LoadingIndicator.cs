using UnityEngine;

namespace Frameworks.Scripts.UI
{
    // A spinner that fades in only after showDelay, so quick loads don't flash. Used inside pages by
    // BackendPage while data loads, and as the base of the full-screen LoadingOverlay.
    public class LoadingIndicator : MonoBehaviour
    {
        [SerializeField] private CanvasGroup visuals;
        [SerializeField] private RectTransform spinner;
        [SerializeField] private float showDelay = 0.15f;
        [SerializeField] private float fadeDuration = 0.15f;
        [SerializeField] private float spinDegreesPerSecond = 360f;

        private float _shownAt;

        public virtual void Show()
        {
            if (gameObject.activeSelf)
                return;
            _shownAt = Time.unscaledTime;
            if (visuals != null)
                visuals.alpha = 0f;
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);

        public void SetVisible(bool visible)
        {
            if (visible)
                Show();
            else
                Hide();
        }

        private void Update()
        {
            if (visuals != null)
                visuals.alpha = Mathf.Clamp01((Time.unscaledTime - _shownAt - showDelay) / Mathf.Max(fadeDuration, 0.01f));
            if (spinner != null)
                spinner.Rotate(0f, 0f, -spinDegreesPerSecond * Time.unscaledDeltaTime);
        }
    }
}
