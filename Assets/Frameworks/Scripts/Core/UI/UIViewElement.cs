namespace Frameworks.Scripts.Core.UI
{
    public class UIViewElement<T> : UIViewBase where T : UIViewModel
    {
        public virtual void Bind(T viewModel)
        {
            // Implement binding logic here
        }
    }
}