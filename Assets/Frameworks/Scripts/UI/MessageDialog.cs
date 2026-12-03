using R3;
using TMPro;
using UnityEngine;

namespace Frameworks.Scripts.UI
{
    public class MessageDialog : MessageDialog<MessageDialogViewModel>
    { }
    
    public class MessageDialog<T> : Dialog<T> where T : MessageDialogViewModel
    {
        [SerializeField]
        private TMP_Text messageText;

        public override void Bind(T viewModel)
        {
            base.Bind(viewModel);
            viewModel.Message.Subscribe(message =>
            {
                messageText.text = message;
            }).AddTo(this);
        }
    }
}