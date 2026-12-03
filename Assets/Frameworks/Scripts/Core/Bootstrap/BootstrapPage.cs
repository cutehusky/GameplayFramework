using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class BootstrapPage : UIViewPage<BootstrapViewModel>
    {
        public Button startButton;
        public Button resumeButton;
        public TMP_Text loadingProgressText;
        public Image progressBar;
        public Image progressBarBg;
        public TMP_Text loadingMessageText;
        public MessageDialog dialog;
        public TMP_Text dialogConfirmText;
        public TMP_Text dialogCancelText;

        protected override void Bind()
        {
            dialog.Bind(ViewModel.DialogViewModel);
            ViewModel.DialogActions.Subscribe(actions =>
            {
                dialogConfirmText.text = actions.Confirm;
                dialogCancelText.text = actions.Cancel;
            }).AddTo(this);
            ViewModel.LoadingMessage.Subscribe(message => loadingMessageText.text = message).AddTo(this);
            ViewModel.ActiveLoadingMessage.Subscribe(loadingMessageText.gameObject.SetActive).AddTo(this);
            ViewModel.ActiveProgress.Subscribe(isActive =>
            {
                loadingProgressText.gameObject.SetActive(isActive);
                progressBar.gameObject.SetActive(isActive);
                progressBarBg.gameObject.SetActive(isActive);
            }).AddTo(this);
            ViewModel.ActiveStartButton.Subscribe(startButton.gameObject.SetActive).AddTo(this);
            ViewModel.ActiveResumeButton.Subscribe(resumeButton.gameObject.SetActive).AddTo(this);
            ViewModel.LoadingProgress.Subscribe(progress =>
            {
                progressBar.fillAmount = progress;
                loadingProgressText.text = $"{progress * 100:F0}%";
            }).AddTo(this);
            startButton.OnClickAsObservable().Subscribe(_ => ViewModel.StartOrResumeAsync().Forget())
                .AddTo(this);
            resumeButton.OnClickAsObservable().Subscribe(_ => ViewModel.StartOrResumeAsync().Forget())
                .AddTo(this);
        }
    }
}
