using Frameworks.Scripts.Core.UI;
using UnityEngine;

namespace Frameworks.Scripts.Core.Auth
{
    public class LoginPageView: UIViewPage<LoginPageViewModel>
    {
        [SerializeField]
        private LoginDialog loginDialog;

        protected override void Bind()
        {
            loginDialog.Bind(ViewModel.LoginDialogViewModel);
        }
    }
}