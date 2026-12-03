using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace Frameworks.Scripts.Utils
{
    public class PendingDownloadItem
    {
        public string BundleName;
        public long SizeInBytes;
        public IResourceLocation Location;
    }

    public class AddressableDownloader
    {
        public static async UniTask<List<PendingDownloadItem>> GetMissingBundlesAsync(
            IEnumerable<string> keys, CancellationToken cancellationToken = default)
        {
            AsyncOperationHandle<IList<IResourceLocation>> locationsHandle = default;
            try
            {
                locationsHandle = Addressables.LoadResourceLocationsAsync(keys, Addressables.MergeMode.Union);
                var locations = await locationsHandle.WithCancellation(cancellationToken);
                return await GetMissingBundlesAsync(locations, cancellationToken);
            }
            finally
            {
                if (locationsHandle.IsValid())
                {
                    Addressables.Release(locationsHandle);
                }
            }
        }

        public static async UniTask DownloadWithProgress(
            IResourceLocation locations,
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default
        )
        {
            await DownloadWithProgressInternal(new List<IResourceLocation> { locations }, onProgress, cancellationToken);
        }
        
        public static async UniTask DownloadWithProgress(
            IList<IResourceLocation> locations,
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default
        )
        {
            await DownloadWithProgressInternal(locations, onProgress, cancellationToken);
        }

        private static async UniTask<List<PendingDownloadItem>> GetMissingBundlesAsync(
            IEnumerable<IResourceLocation> locations,
            CancellationToken cancellationToken = default)
        {
            var missingItems = new List<PendingDownloadItem>();
            var checkedBundles = new HashSet<string>();

            // 1. Collect unique bundle dependencies from those locations
            var uniqueBundleLocations = new List<IResourceLocation>();
            foreach (var location in locations)
            {
                if (checkedBundles.Add(location.PrimaryKey))
                {
                    uniqueBundleLocations.Add(location);
                }
                
                if (location.HasDependencies)
                {
                    foreach (var dep in location.Dependencies)
                    {
                        if (checkedBundles.Add(dep.PrimaryKey))
                        {
                            uniqueBundleLocations.Add(dep);
                        }
                    }
                }
            }

            // 2. Check download size for each unique bundle individually
            foreach (var bundleLoc in uniqueBundleLocations)
            {
                AsyncOperationHandle<long> sizeHandle = default;
                try
                {
                    sizeHandle = Addressables.GetDownloadSizeAsync(bundleLoc);
                    var size = await sizeHandle.WithCancellation(cancellationToken);
                    if (size > 0)
                    {
                        missingItems.Add(new PendingDownloadItem
                        {
                            // Clean up the path/URL to just the filename for UI display
                            BundleName = System.IO.Path.GetFileName(bundleLoc.InternalId),
                            SizeInBytes = size,
                            Location = bundleLoc
                        });
                    }
                }
                finally
                {
                    if (sizeHandle.IsValid())
                    {
                        Addressables.Release(sizeHandle);
                    }
                }
            }
            return missingItems;
        }

        public static async UniTask DownloadWithProgress(
            IList<string> keys,
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default
        )
        {
            await DownloadWithProgressInternal(keys, onProgress, cancellationToken);
        }
        
        public static async UniTask DownloadWithProgress(
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default,
            Func<long, UniTask<bool>> confirmDownload = null
        )
        {
            var allKeys = new List<object>();
            foreach (var locator in Addressables.ResourceLocators)
            {
                allKeys.AddRange(locator.Keys);
            }

            if (allKeys.Count == 0) 
                return;
            await DownloadWithProgressInternal(allKeys, onProgress, cancellationToken, confirmDownload);
        }
        
        public static async UniTask<long> GetDownloadSizeAsync(
            CancellationToken cancellationToken = default
        )
        {
            var allKeys = new List<object>();
            foreach (var locator in Addressables.ResourceLocators)
            {
                allKeys.AddRange(locator.Keys);
            }

            if (allKeys.Count == 0)
                return 0;
            return await GetDownloadSizeAsyncInternal(allKeys, cancellationToken);
        }

        public static async UniTask<long> GetDownloadSizeAsync(
            IList<string> keys,
            CancellationToken cancellationToken = default
        )
        {
            return await GetDownloadSizeAsyncInternal(keys, cancellationToken);
        }

        private static async UniTask<long> GetDownloadSizeAsyncInternal(
            IEnumerable keys,
            CancellationToken cancellationToken = default
        )
        {
            AsyncOperationHandle<long> sizeHandle = default;
            try
            {
                sizeHandle = Addressables.GetDownloadSizeAsync(keys);
                await sizeHandle.WithCancellation(cancellationToken);
                var totalBytes = sizeHandle.Result;
                return totalBytes;
            }
            finally
            {
                if (sizeHandle.IsValid())
                {
                    Addressables.Release(sizeHandle);
                }
            }
        }

        private static async UniTask DownloadWithProgressInternal(
            IEnumerable keys,
            Action<float, long, long> onProgress,
            CancellationToken cancellationToken = default,
            Func<long, UniTask<bool>> confirmDownload = null
        )
        {
            var totalBytes = await GetDownloadSizeAsyncInternal(keys, cancellationToken);
            if (totalBytes <= 0)
            {
                onProgress?.Invoke(1f, 0, 0);
                Debug.Log("[Addressables] No download needed, all assets are already cached.");
                return;
            }

            if (confirmDownload != null &&
                !await confirmDownload(totalBytes).AttachExternalCancellation(cancellationToken))
                return;

            cancellationToken.ThrowIfCancellationRequested();
            AsyncOperationHandle downloadHandle = default;
            try
            {
                downloadHandle = Addressables.DownloadDependenciesAsync(keys, Addressables.MergeMode.Union);
                while (!downloadHandle.IsDone)
                {
                    var status = downloadHandle.GetDownloadStatus();
                    onProgress?.Invoke(status.Percent, status.DownloadedBytes, status.TotalBytes);
                    await UniTask.Delay(100,  cancellationToken: cancellationToken);
                }

                if (downloadHandle.Status != AsyncOperationStatus.Succeeded)
                {
                    throw new Exception($"[Addressables] Download failed: {downloadHandle.OperationException}");
                }

                onProgress?.Invoke(1f, totalBytes, totalBytes);
            }
            finally
            {
                if (downloadHandle.IsValid())
                {
                    Addressables.Release(downloadHandle);
                }
            }
        }
        
        public static async UniTask RefreshCatalogAsync(
            CancellationToken cancellationToken = default
        )
        {
            // 1. Make sure Addressables is initialized
            await Addressables.InitializeAsync().ToUniTask(cancellationToken: cancellationToken);

            AsyncOperationHandle<List<string>> checkHandle = default;
            AsyncOperationHandle updateHandle = default;
            try
            {
                // 2. Check remote server for any newer catalog .hash files   
                checkHandle = Addressables.CheckForCatalogUpdates(autoReleaseHandle: false);
                var catalogsToUpdate = await checkHandle.ToUniTask(cancellationToken: cancellationToken);

                if (checkHandle.Status != AsyncOperationStatus.Succeeded)
                {
                    throw new Exception($"Failed to check catalog updates: {checkHandle.OperationException}");
                }

                // 3. If outdated catalogs were found, download and apply the new catalog JSON
                if (catalogsToUpdate is { Count: > 0 })
                {
                    Debug.Log($"Updating {catalogsToUpdate.Count} catalog(s)...");
            
                    updateHandle = Addressables.UpdateCatalogs(catalogsToUpdate, autoReleaseHandle: false);
                    await updateHandle.ToUniTask(cancellationToken: cancellationToken);

                    if (updateHandle.Status != AsyncOperationStatus.Succeeded)
                    {
                        throw new Exception("Failed to download updated catalog!");
                    }
                }
                else
                {
                    Debug.Log("Catalog is already up to date.");
                }
            } finally {
                if (checkHandle.IsValid())
                {
                    Addressables.Release(checkHandle);
                }
                if (updateHandle.IsValid())
                {
                    Addressables.Release(updateHandle);
                }
            }
        }
    }
}
