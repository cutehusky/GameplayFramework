using System;
using Frameworks.Scripts.Core.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.UI
{
    public class DialogView : UIViewElement<DialogViewModel>
    {
        [SerializeField]
        private Button bg;
        [SerializeField]
        private Button closeBtn;
        [SerializeField]
        private Button confirmBtn;
        [SerializeField]
        private TMP_Text titleText;
        [SerializeField]
        private TMP_Text messageText;
    
        public override void Bind(DialogViewModel viewModel)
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
            viewModel.Message.Subscribe(message =>
            {
                messageText.text = message;
            }).AddTo(this);
        }
    }
    
    public class DialogViewModel : UIViewModel
    {
        private ReactiveProperty<bool> _isVisible = new(false);
        private ReactiveProperty<string> _message = new(string.Empty);
        private ReactiveProperty<string> _title = new(string.Empty);
        
        public Func<bool> OnClose { get; set; }
        public Func<bool> OnConfirm { get; set; }
        public Action OnShow { get; set; }
        
        public ReadOnlyReactiveProperty<bool> IsVisible => _isVisible.ToReadOnlyReactiveProperty();
        public ReadOnlyReactiveProperty<string> Message => _message.ToReadOnlyReactiveProperty();
        public ReadOnlyReactiveProperty<string> Title => _title.ToReadOnlyReactiveProperty();
        
        public void Close()
        {
            var res = OnClose?.Invoke();
            if (res.HasValue && !res.Value)
            {
                return;
            }
            _isVisible.Value = false;
        }
        
        public void Confirm()
        {
            var res = OnConfirm?.Invoke();
            if (res.HasValue && !res.Value)
            {
                return;
            }
            _isVisible.Value = false;
        }
        
        public void Show(string title, string message)
        {
            _title.Value = title;
            _message.Value = message;
            _isVisible.Value = true;
            OnShow?.Invoke();
        }
    }
}
