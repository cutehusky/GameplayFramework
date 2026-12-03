using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class BootstrapService : Singleton<BootstrapService>
    {
        public UniTask LoadResourceCatalogAsync(CancellationToken cancellationToken = default)
        {
            return AddressableDownloader.RefreshCatalogAsync(cancellationToken);
        }

        public UniTask DownloadHotUpdateBundlesAsync(
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default)
        {
            return AddressableDownloader.DownloadWithProgress(
                new[] { HybridClrHotUpdateLoader.HotUpdateDllAddress },
                onProgress,
                cancellationToken
            );
        }

        public UniTask LoadHotUpdateAssembliesAsync(CancellationToken cancellationToken = default)
        {
            return HybridClrHotUpdateLoader.LoadHotUpdateAndRunAsync(cancellationToken);
        }

        public UniTask DownloadResourceBundlesAsync(
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default,
            Func<long, UniTask<bool>> confirmDownload = null)
        {
            return AddressableDownloader.DownloadWithProgress(onProgress, cancellationToken, confirmDownload);
        }
    }
}
