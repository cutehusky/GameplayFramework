using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using R3;

namespace Frameworks.Scripts.Core.UI
{
    // A backend list loaded page by page (cursor pagination). ReloadAsync replaces the items with the first page;
    // LoadMoreAsync appends the next one. A reload while a page is still loading wins: the late page is dropped.
    // After a failed LoadMoreAsync, CanLoadMore stays false until the next reload, so a list scrolled to its end
    // doesn't retry (and report the error) every frame.
    public sealed class PagedList<T> : IDisposable
    {
        // cursor: null for the first page, then the previous page's NextCursor.
        public delegate UniTask<PageResult<T>> PageLoader(string cursor, CancellationToken token);

        private readonly ReactiveProperty<IReadOnlyList<T>> _items = new(Array.Empty<T>());
        private readonly ReactiveProperty<bool> _isLoadingMore = new(false);
        private PageLoader _loader;
        private readonly Func<IReadOnlyList<T>, IReadOnlyList<T>, IReadOnlyList<T>> _merge;
        private string _cursor;
        private bool _hasMore;
        private bool _failed;
        private int _generation;

        public PagedList(PageLoader loader = null,
            Func<IReadOnlyList<T>, IReadOnlyList<T>, IReadOnlyList<T>> merge = null)
        {
            _loader = loader;
            _merge = merge;
        }

        public ReadOnlyReactiveProperty<IReadOnlyList<T>> Items => _items;

        // True while LoadMoreAsync waits for the next page.
        public ReadOnlyReactiveProperty<bool> IsLoadingMore => _isLoadingMore;

        public bool HasMore => _hasMore;
        internal string NextCursor => _cursor;

        // Changes when the items are replaced (reload, clear) but not when a page is appended or an item edited,
        // so a view knows whether to scroll back to the top.
        public int Version { get; private set; }

        public bool CanLoadMore => _hasMore && !_failed && !_isLoadingMore.Value && _loader != null;

        // Loads the first page and replaces the items with it. loader, when given, replaces the list's loader
        // (e.g. a new search query). Throws what the loader throws; the items are kept then.
        public async UniTask ReloadAsync(CancellationToken token, PageLoader loader = null)
        {
            if (loader != null)
                _loader = loader;
            if (_loader == null)
                throw new InvalidOperationException("PagedList has no loader.");
            var generation = ++_generation;
            _isLoadingMore.Value = false;
            var page = await _loader(null, token);
            if (generation != _generation || token.IsCancellationRequested)
                return;
            _cursor = page.NextCursor;
            _hasMore = page.HasMore;
            _failed = false;
            Version++;
            _items.Value = page.Items;
        }

        // Appends the next page; does nothing when CanLoadMore is false. Throws what the loader throws.
        public async UniTask LoadMoreAsync(CancellationToken token)
        {
            if (!CanLoadMore)
                return;
            var generation = _generation;
            _isLoadingMore.Value = true;
            try
            {
                var page = await _loader(_cursor, token);
                if (generation != _generation || token.IsCancellationRequested)
                    return;
                _cursor = page.NextCursor;
                _hasMore = page.HasMore;
                MergeItems(page.Items);
            }
            catch when (generation == _generation)
            {
                _failed = true;
                throw;
            }
            finally
            {
                if (generation == _generation && !token.IsCancellationRequested)
                    _isLoadingMore.Value = false;
            }
        }

        public void MergeItems(IReadOnlyList<T> incoming)
        {
            if (incoming.Count == 0)
                return;
            if (_merge != null)
            {
                _items.Value = _merge(_items.Value, incoming);
                return;
            }
            var items = new List<T>(_items.Value);
            items.AddRange(incoming);
            _items.Value = items;
        }

        // Empties the list and forgets its position (a page still loading is dropped).
        public void Clear()
        {
            _generation++;
            _cursor = null;
            _hasMore = false;
            _failed = false;
            _isLoadingMore.Value = false;
            Version++;
            _items.Value = Array.Empty<T>();
        }

        // Local edits after an action succeeded, so the list doesn't need a reload.
        public void RemoveAll(Predicate<T> match)
        {
            var items = new List<T>(_items.Value);
            if (items.RemoveAll(match) > 0)
                _items.Value = items;
        }

        public void Replace(Predicate<T> match, T item)
        {
            var items = new List<T>(_items.Value);
            var index = items.FindIndex(match);
            if (index < 0)
                return;
            items[index] = item;
            _items.Value = items;
        }

        // Merges a freshly loaded first page (in the list's order, newest first) without reloading: items already
        // in the list are replaced (edits, deletions), newer ones go in front, and the scroll position stays.
        // Returns false when the page doesn't overlap the list (it's empty, or more items arrived than one page
        // holds); reload then.
        public bool MergeFirstPage(IReadOnlyList<T> page, Func<T, string> key)
        {
            var items = new List<T>(_items.Value);
            if (items.Count == 0)
                return false;
            var indexByKey = new Dictionary<string, int>();
            for (var i = 0; i < items.Count; i++)
                indexByKey[key(items[i])] = i;
            var newer = new List<T>();
            var overlap = false;
            foreach (var item in page)
            {
                if (indexByKey.TryGetValue(key(item), out var index))
                {
                    overlap = true;
                    items[index] = item;
                }
                else if (!overlap)
                    newer.Add(item);
            }
            if (!overlap && page.Count > 0)
                return false;
            items.InsertRange(0, newer);
            _items.Value = items;
            return true;
        }

        // Re-publishes the items unchanged, so views re-render (e.g. after a flag they show changed).
        public void Touch() => _items.Value = new List<T>(_items.Value);

        public void Dispose()
        {
            _generation++;
            _items.Dispose();
            _isLoadingMore.Dispose();
        }
    }
}

namespace Frameworks.Scripts.Core.UI
{
    public static class PagedListViewExtensions
    {
        // Shows list in view with rows made from prefab; bind fills a row for an item (call row.BeginBind first
        // when the row is a ListRow). Scrolls to the top when the list was reloaded or another list is shown.
        public static void Present<TRow, TItem>(this Frameworks.Scripts.UI.PagedListView view, TRow prefab,
            PagedList<TItem> list, Action<TRow, TItem> bind) where TRow : UnityEngine.Component
        {
            if (view == null)
                throw new InvalidOperationException(
                    "The page's list (PagedListView) is not assigned. Run Tools > Gameplay Framework > " +
                    "Migrate Social Lists To LoopScrollRect, or assign the page's 'list' field.");
            view.Present(list, list.Version, prefab, list.Items.CurrentValue.Count, (row, index) =>
            {
                var items = list.Items.CurrentValue;
                if (index < items.Count)
                    bind(row.GetComponent<TRow>(), items[index]);
            });
        }
    }
}
