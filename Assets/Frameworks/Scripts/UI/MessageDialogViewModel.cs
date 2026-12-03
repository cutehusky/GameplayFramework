using R3;

namespace Frameworks.Scripts.UI
{
    public class MessageDialogViewModel : DialogViewModel
    {
        private readonly ReactiveProperty<string> _message = new(string.Empty);
        
        public ReadOnlyReactiveProperty<string> Message => _message.ToReadOnlyReactiveProperty();
        
        public void SetMessage(string message)
        {
            _message.Value = message;
        }
    }
}