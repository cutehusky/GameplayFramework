using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Chat;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.Social;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.UI
{
    // Shared by the backend pages (social, groups, profile, home): one backend call at a time, a loading
    // indicator while it runs, failures in the error dialog, and cancellation when the page closes.
    // Data loads (LoadAsync) show the page's own indicator and leave the page usable, so Back still works;
    // actions (RunAsync) block the whole screen until the backend answers.
    public abstract class BackendPageViewModel : UIViewModel
    {
        private readonly ReactiveProperty<bool> _isBusy = new(false);
        private readonly ReactiveProperty<bool> _isLoading = new(false);
        private readonly ReactiveProperty<string> _sortLabel = new(null);
        private readonly CancellationTokenSource _lifetime = new();

        // Cached: CancellationTokenSource.Token throws once the source is disposed (page closed mid-call).
        private readonly CancellationToken _lifetimeToken;

        // True while any backend call runs (buttons are disabled).
        public ReadOnlyReactiveProperty<bool> IsBusy => _isBusy;

        // True while a data load (LoadAsync) runs; BackendPage shows its loading indicator meanwhile.
        public ReadOnlyReactiveProperty<bool> IsLoading => _isLoading;

        protected CancellationToken Lifetime => _lifetimeToken;

        // "Sort: Name" for the list on show, or null when it has no sort orders (the page hides its sort button).
        public ReadOnlyReactiveProperty<string> SortLabel => _sortLabel;

        protected BackendPageViewModel()
        {
            _lifetimeToken = _lifetime.Token;
            Disposables.Add(Disposable.Create(() =>
            {
                _lifetime.Cancel();
                _lifetime.Dispose();
            }));
            Disposables.Add(_isBusy);
            Disposables.Add(_isLoading);
            Disposables.Add(_sortLabel);
        }

        public void Back() => UIManager.Instance.PopPage();

        // The sort button: moves the list on show to its next sort order and reloads it from the top.
        public void NextSort()
        {
            if (IsBusy.CurrentValue || CurrentSort is not { } sort)
                return;
            sort.Next();
            ShowSort();
            ReloadForSortAsync().Forget();
        }

        // The sort orders of the list on show, or null when it has none.
        protected virtual SortChoice CurrentSort => null;

        // Reloads the list on show after its sort order changed.
        protected virtual UniTask ReloadForSortAsync() => UniTask.CompletedTask;

        // Updates SortLabel; call when the list on show changes (e.g. another tab).
        protected void ShowSort() => _sortLabel.Value = CurrentSort is { } sort ? $"Sort: {sort.Label}" : null;

        public void OpenProfile(string playerId) => PlayerProfilePage.Show(playerId);

        // Opens the direct chat with a player (created on first use). When the player doesn't take messages from
        // the caller (blocked, or friends only), the error dialog says so and nothing opens.
        public async UniTask OpenDirectChatAsync(string playerId)
        {
            if (string.IsNullOrEmpty(playerId))
                return;
            string roomId = null;
            if (await RunAsync(async token => roomId = await ChatApi.OpenDirectChatAsync(playerId, token)))
                ChatRoomPage.Show(roomId);
        }

        // Opens a group's chat; the error dialog explains when the caller isn't a member.
        public async UniTask OpenGroupChatAsync(string groupId)
        {
            if (string.IsNullOrEmpty(groupId))
                return;
            string roomId = null;
            if (await RunAsync(async token => roomId = (await ChatApi.GetGroupRoomAsync(groupId, token)).Id))
                ChatRoomPage.Show(roomId);
        }

        // Shows message in the error dialog, unless the page has closed.
        protected void ShowError(string message)
        {
            if (!Lifetime.IsCancellationRequested)
                UIManager.Instance.ShowError(message);
        }

        // Runs one action (a change on the backend); ignored while another call is running. Blocks the screen
        // with the full-screen loading indicator meanwhile and shows the backend's reason in the error dialog
        // on failure. Returns true on success.
        protected UniTask<bool> RunAsync(Func<CancellationToken, UniTask> action) => CallAsync(action, false);

        // Loads data for the page; like RunAsync, but shows the page's own loading indicator (IsLoading)
        // instead of blocking the screen.
        protected UniTask<bool> LoadAsync(Func<CancellationToken, UniTask> action) => CallAsync(action, true);

        // Appends the next page of list (when the view nears its end). Runs beside other calls without busy state
        // or loading indicator, so the page stays usable; skipped during a full load (it reloads the list anyway).
        // A failure is shown once; the list then stops loading more until it is reloaded (PagedList.CanLoadMore).
        protected async UniTask LoadMoreAsync<T>(PagedList<T> list)
        {
            if (_isLoading.Value || !list.CanLoadMore || Lifetime.IsCancellationRequested)
                return;
            try
            {
                await list.LoadMoreAsync(Lifetime);
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception);
                ShowError(FriendApi.DescribeError(exception));
            }
        }

        private async UniTask<bool> CallAsync(Func<CancellationToken, UniTask> action, bool isLoad)
        {
            if (_isBusy.Value)
                return false;
            _isBusy.Value = true;
            _isLoading.Value = isLoad;
            using var blocking = isLoad ? null : UIManager.Instance.BeginLoading();
            try
            {
                await action(Lifetime);
                return !Lifetime.IsCancellationRequested;
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception);
                ShowError(FriendApi.DescribeError(exception));
                return false;
            }
            finally
            {
                // The view model may already be disposed if the page closed during the call.
                if (!Lifetime.IsCancellationRequested)
                {
                    _isLoading.Value = false;
                    _isBusy.Value = false;
                }
            }
        }
    }
}
