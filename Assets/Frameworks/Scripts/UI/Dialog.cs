using Frameworks.Scripts.Core.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    public class Dialog<T> : UIViewElement<T> where T : DialogViewModel
    {
        [SerializeField]
        private Button bg;
        [SerializeField]
        private Button closeBtn;
        [SerializeField]
        private Button confirmBtn;
        [SerializeField]
        private TMP_Text titleText;
    
        public override void Bind(T viewModel)
        {
            base.Bind(viewModel);
            bg.OnClickAsObservable().Subscribe(_ => viewModel.Close()).AddTo(this);
            confirmBtn.OnClickAsObservable().Subscribe(_ => viewModel.Confirm()).AddTo(this);
            closeBtn.OnClickAsObservable().Subscribe(_ => viewModel.Close()).AddTo(this);
            viewModel.IsVisible.Subscribe(isVisible =>
            {
                gameObject.SetActive(isVisible);
            }).AddTo(this);
            viewModel.Title.Subscribe(title =>
            {
                titleText.text = title;
            }).AddTo(this);
        }
    }
}
