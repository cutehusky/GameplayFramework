using System;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class EntryPointViewModel : UIViewModel
    {
        public EntryPointViewModel()
        {
            LoadingProgress = BootstrapService.Instance.LoadingProgress.AddTo(Disposables);
            LoadingMessage = BootstrapService.Instance.LoadingMessage.AddTo(Disposables);
            ActiveStartButton = _isLoading.CombineLatest(_isFinished, _isFailed, (loading, finished, failed) => !loading && !finished && !failed)
                .ToReadOnlyReactiveProperty().AddTo(Disposables);
            ErrorDialogViewModel.OnClose += () => false;
            ErrorDialogViewModel.OnConfirm += () =>
            {
                Application.Quit();
                return true;
            };
        }
        
        public ReadOnlyReactiveProperty<float> LoadingProgress { get; }
        public ReadOnlyReactiveProperty<string> LoadingMessage { get; }
        private readonly ReactiveProperty<bool> _isLoading = new(false);
        private readonly ReactiveProperty<bool> _isFinished = new(false);
        private readonly ReactiveProperty<bool> _isFailed = new(false);
        public ReadOnlyReactiveProperty<bool> ActiveStartButton { get;  }
        public ReadOnlyReactiveProperty<bool> ActiveProgress => _isLoading.ToReadOnlyReactiveProperty().AddTo(Disposables);
        public ReadOnlyReactiveProperty<bool> ActiveLoadingMessage => _isLoading.ToReadOnlyReactiveProperty().AddTo(Disposables);
        public ReadOnlyReactiveProperty<bool> ActiveContinueButton => _isFinished.ToReadOnlyReactiveProperty().AddTo(Disposables);
        
        public DialogViewModel ErrorDialogViewModel { get; } = new();
        
        public async UniTask OnStartButtonClicked()
        {
            _isLoading.Value = true;

            try
            {
                await BootstrapService.Instance.Load();
                _isLoading.Value = false;
                _isFinished.Value = true;
            }
            catch (Exception e)
            {
                Debug.LogError($"Bootstrap process failed with exception: {e.Message}");
                _isLoading.Value = false;
                _isFailed.Value = true;
                ErrorDialogViewModel.Show("Error", "Bootstrap process failed. Please check the logs for details. \nError: " + e.Message);
            }
        }
    }
}