using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine.UI;
using Button = UnityEngine.UI.Button;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class EntryPointView : UIViewPage<EntryPointViewModel>
    {
        public Button startButton;
        public Button continueButton;
        public TMP_Text loadingProgressText;
        public Image progressBar;
        public Image progressBarBg;
        public TMP_Text loadingMessageText;
        public DialogView dialogViewView;

        protected override void Bind()
        {
            dialogViewView.Bind(ViewModel.ErrorDialogViewModel);
            ViewModel.LoadingMessage.Subscribe((message) =>
            {
                loadingMessageText.text = message;
            }).AddTo(this);
            ViewModel.ActiveProgress.Subscribe((isActive) =>
            {
                loadingProgressText.gameObject.SetActive(isActive);
                progressBar.gameObject.SetActive(isActive);
                progressBarBg.gameObject.SetActive(isActive);
            }).AddTo(this);
            ViewModel.ActiveLoadingMessage.Subscribe((isActive) =>
            {
                loadingMessageText.gameObject.SetActive(isActive);
            }).AddTo(this);
            ViewModel.ActiveStartButton.Subscribe((isActive) =>
            {
                startButton.gameObject.SetActive(isActive);
            }).AddTo(this);
            ViewModel.LoadingProgress.Subscribe((progress) =>
            {
                progressBar.fillAmount = progress;
            }).AddTo(this);
            ViewModel.ActiveContinueButton.Subscribe((isActive) =>
            {
                continueButton.gameObject.SetActive(isActive);
            }).AddTo(this);
            ViewModel.LoadingProgress.Subscribe((progress) =>
            {
                loadingProgressText.text = $"{progress * 100:F2}%";
            }).AddTo(this);
            startButton.OnClickAsObservable().Subscribe(_ => ViewModel.OnStartButtonClicked().Forget())
                .AddTo(this);
        }
    }
}