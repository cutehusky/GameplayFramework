using Frameworks.Scripts.Core.UI;

namespace Frameworks.Scripts.Core.Auth
{
    public class LoginPageViewModel : UIViewModel
    {
        public LoginDialogViewModel LoginDialogViewModel { get; } = new();

        public LoginPageViewModel()
        {
            Disposables.Add(LoginDialogViewModel);
        }
    }
}
