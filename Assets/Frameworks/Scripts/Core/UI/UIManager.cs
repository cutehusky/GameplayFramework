using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.UI;
using Frameworks.Scripts.Utils;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;

namespace Frameworks.Scripts.Core.UI
{
    public class UIManager : GlobalSingleton<UIManager>
    {
        public override void OnInstanceInitialize()
        {
            Debug.Log("UIManager instance initialized.");
            if (bootstrapPage != null)
            {
                ShowPage(bootstrapPage);
            }
        }

        public override void OnInstanceDestroy()
        {
            Debug.Log("UIManager instance destroyed.");
        }
        
        public readonly Stack<GameObject> PageStack = new ();

        [SerializeField] 
        public GameObject bootstrapPage; // Reference directly to the entry page prefab
        
        [Serializable]
        public struct Entry
        {
            public string key;
            public AssetReferenceGameObject address;
            public GameObject prefab;
        }

        [SerializeField] private List<Entry> pageRegistry = new();
        private Dictionary<string, GameObject> _pageCache = new();
        
        [SerializeField] 
        public Canvas canvas;
        [SerializeField]
        public EventSystem eventSystem;

        // Shared overlays, drawn on their own canvas above every page.
        [Header("Overlays")]
        [SerializeField] private LoadingOverlay loadingOverlayPrefab;
        [SerializeField] private MessageDialog errorDialogPrefab;
        [SerializeField] private string errorTitle = "Something went wrong";

        private RectTransform _overlayRoot;
        private LoadingOverlay _loadingOverlay;
        private MessageDialog _errorDialog;
        private readonly MessageDialogViewModel _errorDialogViewModel = new();
        private int _loadingCount;

        // Shows the full-screen loading indicator until the returned scope is disposed. Scopes nest: the
        // indicator stays up until the last one ends.
        public IDisposable BeginLoading()
        {
            if (_loadingCount++ == 0)
            {
                if (_loadingOverlay == null && loadingOverlayPrefab != null)
                    _loadingOverlay = Instantiate(loadingOverlayPrefab, OverlayRoot());
                if (_loadingOverlay != null)
                    _loadingOverlay.Show();
            }
            return new LoadingScope(this);
        }

        // Shows message in the error dialog (replacing any error already shown).
        public void ShowError(string message, string title = null)
        {
            if (string.IsNullOrEmpty(message))
                return;
            if (_errorDialog == null)
            {
                if (errorDialogPrefab == null)
                {
                    Debug.LogWarning($"UIManager has no error dialog prefab: {message}");
                    return;
                }
                _errorDialog = Instantiate(errorDialogPrefab, OverlayRoot());
                _errorDialog.Bind(_errorDialogViewModel);
            }
            _errorDialogViewModel.SetMessage(message);
            _errorDialogViewModel.Show(string.IsNullOrEmpty(title) ? errorTitle : title);
            // Above the loading indicator.
            _errorDialog.transform.SetAsLastSibling();
        }

        private void EndLoading()
        {
            if (_loadingCount == 0 || --_loadingCount > 0)
                return;
            if (_loadingOverlay != null)
                _loadingOverlay.Hide();
        }

        internal RectTransform OverlayRoot()
        {
            if (_overlayRoot != null)
                return _overlayRoot;
            var root = new GameObject("Overlays", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            _overlayRoot = (RectTransform)root.transform;
            _overlayRoot.SetParent(canvas.transform, false);
            _overlayRoot.anchorMin = Vector2.zero;
            _overlayRoot.anchorMax = Vector2.one;
            _overlayRoot.offsetMin = Vector2.zero;
            _overlayRoot.offsetMax = Vector2.zero;
            var overlayCanvas = root.GetComponent<Canvas>();
            overlayCanvas.overrideSorting = true;
            overlayCanvas.sortingOrder = canvas.sortingOrder + 100;
            return _overlayRoot;
        }

        private sealed class LoadingScope : IDisposable
        {
            private UIManager _owner;

            public LoadingScope(UIManager owner) => _owner = owner;

            public void Dispose()
            {
                var owner = _owner;
                _owner = null;
                if (owner != null)
                    owner.EndLoading();
            }
        }

        public void PopPage()
        {
            if (PageStack.Count > 0)
            {
                var page = PageStack.Pop();
                if (page != null)
                {
                    Destroy(page);
                }
            }
        }
        
        public GameObject GetTopPage()
        {
            if (PageStack.Count > 0)
            {
                return PageStack.Peek();
            }
            return null;
        }
        
        public async UniTask LoadPageAssetReference()
        {
            async UniTask LoadPage(string key, AssetReferenceGameObject address)
            {
                try
                {
                    var res = await Addressables.LoadAssetAsync<GameObject>(address).ToUniTask();
                    _pageCache[key] = res;
                }
                catch (Exception e)
                {
                    Debug.LogError($"Failed to load page asset for entry '{key}': {e.Message}");
                }
            }
            
            var asyncTaskList = new List<UniTask>();
            foreach (var entry in pageRegistry)
            {
                if (entry.address != null && entry.address.RuntimeKeyIsValid())
                {
                    asyncTaskList.Add(LoadPage(entry.key, entry.address));
                }
                else if (entry.prefab != null)
                {
                    _pageCache[entry.key] = entry.prefab;
                } else 
                {
                    Debug.LogWarning($"UIManager page registry entry '{entry.key}' has no prefab or addressable reference.");
                }
            }
            await UniTask.WhenAll(asyncTaskList);
        }
        
        // Shows the page prefab registered under the page type's name (e.g. "SocialPage") and returns its
        // component. Synchronous, so the registry entry must hold a prefab rather than an addressable reference.
        public TPage ShowPage<TPage>(bool replaceCurrent = false) where TPage : UIViewBase
        {
            var key = typeof(TPage).Name;
            if (!_pageCache.TryGetValue(key, out var prefab) )
                throw new Exception($"No page prefab registered under '{key}' in the UIManager page registry.");
            var instance = ShowPage(prefab, replaceCurrent);
            if (!instance.TryGetComponent<TPage>(out var page))
                throw new Exception($"The page prefab registered under '{key}' has no {key} component.");
            return page;
        }

        public GameObject ShowPage(
            GameObject page,
            bool replaceCurrent = false
        )
        {
            var instance = Instantiate(page, canvas.transform);
            if (replaceCurrent)
                PopPage();

            PageStack.Push(instance);
            return instance;
        }
    }
}
