using System;
using System.Threading;
using Cysharp.Threading.Tasks;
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
        private readonly CancellationTokenSource _lifetime = new();

        // Cached: CancellationTokenSource.Token throws once the source is disposed (page closed mid-call).
        private readonly CancellationToken _lifetimeToken;

        // True while any backend call runs (buttons are disabled).
        public ReadOnlyReactiveProperty<bool> IsBusy => _isBusy;

        // True while a data load (LoadAsync) runs; BackendPage shows its loading indicator meanwhile.
        public ReadOnlyReactiveProperty<bool> IsLoading => _isLoading;

        protected CancellationToken Lifetime => _lifetimeToken;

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
        }

        public void Back() => UIManager.Instance.PopPage();

        public void OpenProfile(string playerId) => PlayerProfilePage.Show(playerId);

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
