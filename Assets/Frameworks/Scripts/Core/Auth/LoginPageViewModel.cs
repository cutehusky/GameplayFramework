using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Home;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Auth
{
    public class LoginPageViewModel : UIViewModel
    {
        private IDisposable _openHomeOnSignIn;

        public LoginDialogViewModel LoginDialogViewModel { get; } = new();

        public LoginPageViewModel()
        {
            Disposables.Add(LoginDialogViewModel);
            Disposables.Add(Disposable.Create(() => _openHomeOnSignIn?.Dispose()));
        }

        // Once signed in (including a session restored before the page opened), the Home page replaces this one.
        public override void OnPageShown()
        {
            _openHomeOnSignIn?.Dispose();
            _openHomeOnSignIn = LoginDialogViewModel.State
                .Where(state => state == LoginFormState.SignedIn)
                .Take(1)
                .Subscribe(_ => OpenHomeAsync().Forget());
        }

        public override void OnPageHidden()
        {
            _openHomeOnSignIn?.Dispose();
            _openHomeOnSignIn = null;
        }

        private static async UniTaskVoid OpenHomeAsync()
        {
            // OnPageShown runs while UIManager is still creating this page: wait until it is on the page stack,
            // so replacing the current page removes the Login page and not the one below it.
            await UniTask.Yield();
            UIManager.Instance.ShowPage<HomePage>(replaceCurrent: true);
        }
    }
}
