using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using R3;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class BootstrapService: Singleton<BootstrapService>
    {
        private readonly ReactiveProperty<float> _loadingProgress = new(0f);
        private readonly ReactiveProperty<string> _loadingMessage = new(string.Empty);
        
        public ReadOnlyReactiveProperty<float> LoadingProgress => _loadingProgress.ToReadOnlyReactiveProperty();
        public ReadOnlyReactiveProperty<string> LoadingMessage => _loadingMessage.ToReadOnlyReactiveProperty();

        public async UniTask Load(
            CancellationToken cancellationToken = default
        )
        {
            _loadingMessage.Value = "Loading resources catalog...";
            _loadingProgress.Value = 0f;
            await AddressableDownloader.RefreshCatalogAsync(cancellationToken);
            _loadingMessage.Value = "Loaded resources catalog successfully.";
            _loadingProgress.Value = 1f;
            await UniTask.Delay(500, cancellationToken: cancellationToken);
            
            _loadingMessage.Value = "Loading hot update bundles...";
            _loadingProgress.Value = 0f;
            await AddressableDownloader.DownloadWithProgress(
                new List<string>
                {
                    HybridClrHotUpdateLoader.HotUpdateDllAddress, /*HybridClrHotUpdateLoader.AotMetaAssemblyFilesLabel*/
                },
                (progress, downloadedBytes, totalBytes) =>
                {
                    _loadingProgress.Value = progress;
                    _loadingMessage.Value =
                        $"Downloading hot update bundle: {downloadedBytes}/{totalBytes} bytes ({progress * 100:F2}%)";
                },
                cancellationToken
            );
            await UniTask.Delay(500, cancellationToken: cancellationToken);
            
            _loadingMessage.Value = "Loading HybridCLR hot update assemblies...";
            _loadingProgress.Value = 0f;
            await HybridClrHotUpdateLoader.LoadHotUpdateAndRunAsync(cancellationToken);
            _loadingMessage.Value = "Loaded HybridCLR hot update assemblies successfully.";
            _loadingProgress.Value = 1f;
            await UniTask.Delay(500, cancellationToken: cancellationToken);
            
            _loadingMessage.Value = "Loading Resources bundle...";
            _loadingProgress.Value = 0f;
            await AddressableDownloader.DownloadWithProgress(
                (progress, downloadedBytes, totalBytes) =>
                {
                    _loadingProgress.Value = progress;
                    _loadingMessage.Value =
                        $"Downloading resources bundle: {downloadedBytes}/{totalBytes} bytes ({progress * 100:F2}%)";
                },
                cancellationToken
            );
            await UniTask.Delay(500, cancellationToken: cancellationToken);
        }
    }
}