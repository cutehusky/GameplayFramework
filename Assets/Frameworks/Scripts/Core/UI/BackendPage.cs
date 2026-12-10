using Frameworks.Scripts.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.UI
{
    // Base of the pages that load their data from the backend (social, groups, profile, home). Shows the page's
    // loading indicator (and dims the list) while the view model loads data (BackendPageViewModel.LoadAsync), and
    // keeps the "nothing here" label hidden until the load finishes, so it doesn't flash before the data arrives.
    public abstract class BackendPage<T> : UIViewPage<T> where T : BackendPageViewModel, new()
    {
        [Header("Loading")]
        [Tooltip("Spinner shown inside the page while data loads; usually centred over the list area.")]
        [SerializeField] private LoadingIndicator loadingIndicator;
        [Tooltip("Optional: content dimmed while data loads (e.g. the list), so the spinner stands out over old rows.")]
        [SerializeField] private CanvasGroup dimWhileLoading;
        [SerializeField, Range(0f, 1f)] private float dimmedAlpha = 0.35f;

        private GameObject _emptyLabel;
        private bool _isEmpty;

        protected sealed override void Bind()
        {
            if (loadingIndicator != null)
                loadingIndicator.Hide();
            BindPage();
            ViewModel.IsLoading.Subscribe(loading =>
            {
                if (loadingIndicator != null)
                    loadingIndicator.SetVisible(loading);
                if (dimWhileLoading != null)
                    dimWhileLoading.alpha = loading ? dimmedAlpha : 1f;
                UpdateEmptyLabel();
            }).AddTo(this);
        }

        // Binds the page's own controls (in place of UIViewPage.Bind).
        protected abstract void BindPage();

        // Shows label when the list is empty, except while data is loading.
        protected void SetEmpty(Component label, bool isEmpty)
        {
            _emptyLabel = label.gameObject;
            _isEmpty = isEmpty;
            UpdateEmptyLabel();
        }

        private void UpdateEmptyLabel()
        {
            if (_emptyLabel != null)
                _emptyLabel.SetActive(_isEmpty && !ViewModel.IsLoading.CurrentValue);
        }
    }
}
