using UnityEngine;

namespace Frameworks.Scripts.UI
{
    // Full-screen loading indicator: blocks input as soon as it is shown, and fades in its dimmed backdrop and
    // spinner only after showDelay, so quick calls don't flash. Shown and hidden by UIManager.BeginLoading.
    [RequireComponent(typeof(CanvasGroup))]
    public class LoadingOverlay : LoadingIndicator
    {
        public override void Show()
        {
            base.Show();
            transform.SetAsLastSibling();
        }
    }
}
