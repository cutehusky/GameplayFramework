using System;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.UI
{
    public class DialogViewModel : UIViewModel
    {
        private readonly ReactiveProperty<bool> _isVisible = new(false);
        private readonly ReactiveProperty<string> _title = new(string.Empty);
        
        public Func<bool> OnClose { get; set; }
        public Func<bool> OnConfirm { get; set; }
        public Action OnShow { get; set; }
        
        public ReadOnlyReactiveProperty<bool> IsVisible => _isVisible.ToReadOnlyReactiveProperty();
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
        
        public void Show(string title)
        {
            _title.Value = title;
            _isVisible.Value = true;
            OnShow?.Invoke();
        }
    }
}