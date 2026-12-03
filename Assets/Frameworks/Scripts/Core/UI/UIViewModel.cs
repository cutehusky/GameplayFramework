using System;
using R3;

namespace Frameworks.Scripts.Core.UI
{
    public class UIViewModel : IDisposable
    {
        protected readonly CompositeDisposable Disposables = new();
        
        public virtual void OnPageShown()
        {
        }
        
        public virtual void OnPageHidden()
        {
        }

        public void Dispose()
        {
            Disposables.Dispose();
        }
    }
}