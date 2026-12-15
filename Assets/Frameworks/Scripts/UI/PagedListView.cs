using System;
using System.Collections.Generic;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    // A recycling list on LoopScrollRect (Plugins/LoopScrollRect): only the rows in view exist, and rows that
    // scroll out are reused for the ones scrolling in. Put it next to a LoopVerticalScrollRect whose content has a
    // VerticalLayoutGroup (and its pivot and anchors at the top); rows need a preferred height (layout group or
    // LayoutElement).
    //
    // The page calls Show(prefab, count, provide) to (re)fill the list and Refresh(count) after items were
    // appended, removed or changed. provide(row, index) fills a row; rows are reused, so it must reset everything
    // it sets (ListRow.BeginBind clears the old listeners). NearEnd fires every frame while the last row is within
    // loadMoreThreshold rows of the end, so the page can load the next page (PagedList guards against repeats).
    public class PagedListView : MonoBehaviour, LoopScrollPrefabSource, LoopScrollDataSource
    {
        [SerializeField] private LoopScrollRect scrollRect;
        [Tooltip("Load the next page when the last visible row is this close to the end of the list.")]
        [SerializeField, Min(0)] private int loadMoreThreshold = 4;
        [Tooltip("Optional: shown while the next page loads; keep it outside the scroll content.")]
        [SerializeField] private GameObject loadingMoreIndicator;

        private readonly Stack<GameObject> _pool = new();
        private readonly Subject<Unit> _nearEnd = new();
        private GameObject _prefab;
        private Action<GameObject, int> _provide;
        private int _count;
        private object _source;
        private int _sourceVersion;
        private bool _initialized;
        private bool _started;
        // A fill asked for before Start or while inactive: LoopScrollRect can't lay out rows then, so it runs
        // (from the top) once the view is started and active.
        private bool _pendingRefill;

        public Observable<Unit> NearEnd => _nearEnd;

        public int Count => _count;
        private int _pendingIndex;
        private float _pendingOffset;

        public int FirstVisible(out float offset)
        {
            offset = 0;
            return CanLayOut && !_pendingRefill && _count > 0 && scrollRect.content.childCount > 0
                ? scrollRect.GetFirstItem(out offset) : -1;
        }

        public void ScrollTo(int index, float offset = 0)
        {
            if (_provide == null) return;
            _pendingIndex = Mathf.Clamp(index, 0, Mathf.Max(0, _count - 1));
            _pendingOffset = _count == 0 ? 0 : Mathf.Max(0, offset);
            _pendingRefill = true;
            ApplyPendingRefill();
        }

        // Pages render while they bind (in their own Awake), which may come before this component's Awake.
        private void Awake() => EnsureInitialized();

        private void Start()
        {
            _started = true;
            ApplyPendingRefill();
        }

        private void OnEnable() => ApplyPendingRefill();

        private void EnsureInitialized()
        {
            if (_initialized)
                return;
            if (scrollRect == null)
                scrollRect = GetComponent<LoopScrollRect>();
            if (scrollRect == null)
                throw new InvalidOperationException(
                    $"{name}: PagedListView needs a LoopScrollRect (e.g. LoopVerticalScrollRect) on the same object.");
            scrollRect.prefabSource = this;
            scrollRect.dataSource = this;
            _initialized = true;
            SetLoadingMore(false);
        }

        private bool CanLayOut => _started && isActiveAndEnabled;

        private void ApplyPendingRefill()
        {
            if (!_pendingRefill || !CanLayOut)
                return;
            _pendingRefill = false;
            scrollRect.StopMovement();
            scrollRect.totalCount = _count;
            scrollRect.RefillCells(_pendingIndex, _pendingOffset);
            _pendingIndex = 0;
            _pendingOffset = 0;
        }

        private void OnDestroy() => _nearEnd.Dispose();

        // Fills the list with count rows made from prefab, scrolled to the top. A different prefab than last time
        // (another tab) drops the pooled rows of the old one.
        public void Show(Component prefab, int count, Action<GameObject, int> provide,
            int firstIndex = 0, float offset = 0)
        {
            EnsureInitialized();
            var prefabObject = prefab.gameObject;
            if (_prefab != prefabObject)
            {
                if (CanLayOut)
                    scrollRect.ClearCells();
                while (_pool.Count > 0)
                    Destroy(_pool.Pop());
                _prefab = prefabObject;
            }
            _provide = provide;
            _count = count;
            ScrollTo(firstIndex, offset);
        }

        // Show when source (the list behind the rows), its version or the prefab changed since the last call;
        // otherwise Refresh, keeping the scroll position (a page was appended or items changed).
        public void Present(object source, int version, Component prefab, int count, Action<GameObject, int> provide)
        {
            if (!ReferenceEquals(source, _source) || version != _sourceVersion || _prefab != prefab.gameObject)
            {
                _source = source;
                _sourceVersion = version;
                Show(prefab, count, provide);
                return;
            }
            _provide = provide;
            Refresh(count);
        }

        // Updates the rows for a new count (items appended or removed) or changed items, keeping the scroll
        // position.
        public void Refresh(int count)
        {
            if (_provide == null)
                return;
            _count = count;
            if (!CanLayOut || _pendingRefill)
            {
                _pendingRefill = true;
                ApplyPendingRefill();
                return;
            }
            var first = Mathf.Clamp(scrollRect.GetFirstItem(out var offset), 0, Mathf.Max(0, count - 1));
            scrollRect.totalCount = count;
            scrollRect.RefillCells(first, Mathf.Max(0f, offset));
        }

        // Re-runs provide on the visible rows (e.g. to re-enable buttons), without touching the layout.
        public void RefreshVisible()
        {
            if (_provide != null && CanLayOut && !_pendingRefill)
                scrollRect.RefreshCells();
        }

        public void SetLoadingMore(bool loading)
        {
            if (loadingMoreIndicator != null)
                loadingMoreIndicator.SetActive(loading);
        }

        private void LateUpdate()
        {
            if (_count == 0 || _provide == null || _pendingRefill || scrollRect.content.childCount == 0)
                return;
            if (scrollRect.GetLastItem(out _) >= _count - 1 - loadMoreThreshold)
                _nearEnd.OnNext(Unit.Default);
        }

        GameObject LoopScrollPrefabSource.GetObject(int index)
        {
            var row = _pool.Count > 0 ? _pool.Pop() : Instantiate(_prefab);
            row.SetActive(true);
            return row;
        }

        void LoopScrollPrefabSource.ReturnObject(Transform row)
        {
            row.gameObject.SetActive(false);
            row.SetParent(transform, false);
            _pool.Push(row.gameObject);
        }

        void LoopScrollDataSource.ProvideData(Transform row, int index)
        {
            if (index >= 0 && index < _count)
                _provide?.Invoke(row.gameObject, index);
        }
    }
}
