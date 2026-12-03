namespace Frameworks.Scripts.Core.UI
{
    public abstract class UIViewPage<T> : UIViewBase where T : UIViewModel, new()
    {
        protected readonly T ViewModel = new();
        protected abstract void Bind();
        
        public void Awake()
        {
            Bind();
        }
        
        public void OnEnable()
        {
            ViewModel.OnPageShown();
        }
        
        public void OnDisable()
        {
            ViewModel.OnPageHidden();
        }
        
        public void OnDestroy()
        {
            ViewModel.Dispose();
        }
    }
}