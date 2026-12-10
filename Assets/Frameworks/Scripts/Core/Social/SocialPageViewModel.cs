using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Social
{
    // Shared by the friend pages: one action at a time, a status line, and cancellation when the page closes.
    public abstract class SocialPageViewModel : UIViewModel
    {
        private readonly ReactiveProperty<bool> _isBusy = new(false);
        private readonly ReactiveProperty<string> _status = new(string.Empty);
        private readonly CancellationTokenSource _lifetime = new();

        public ReadOnlyReactiveProperty<bool> IsBusy => _isBusy;
        public ReadOnlyReactiveProperty<string> Status => _status;

        protected CancellationToken Lifetime => _lifetime.Token;

        protected SocialPageViewModel()
        {
            Disposables.Add(Disposable.Create(() =>
            {
                _lifetime.Cancel();
                _lifetime.Dispose();
            }));
            Disposables.Add(_isBusy);
            Disposables.Add(_status);
        }

        public void Back() => UIManager.Instance.PopPage();

        public void OpenProfile(string playerId) => PlayerProfilePage.Show(playerId);

        protected void SetStatus(string message) => _status.Value = message ?? string.Empty;

        // Runs one backend call; ignored while another is running. On success shows successMessage
        // (or clears the status); on failure shows the backend's reason. Returns true on success.
        protected async UniTask<bool> RunAsync(Func<CancellationToken, UniTask> action, string successMessage = null)
        {
            if (_isBusy.Value)
                return false;
            _isBusy.Value = true;
            try
            {
                await action(Lifetime);
                if (Lifetime.IsCancellationRequested)
                    return false;
                _status.Value = successMessage ?? string.Empty;
                return true;
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception);
                if (!Lifetime.IsCancellationRequested)
                    _status.Value = FriendApi.DescribeError(exception);
                return false;
            }
            finally
            {
                // The view model may already be disposed if the page closed during the call.
                if (!Lifetime.IsCancellationRequested)
                    _isBusy.Value = false;
            }
        }
    }
}
