#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public class AssetBundleLoader
    {
        private AssetBundleManifest? _manifest;
        
        private readonly string _baseUrl;
        public AssetBundleLoader(string baseUrl)
        {
            _baseUrl = baseUrl;
        }

        /// <summary>
        /// 1. Download/Load the master manifest bundle (named after your platform/output folder).
        /// </summary>
        public async UniTask LoadMasterManifestAsync(
            string manifestBundleName,
            Action<float, string>? onProgress = null,
            CancellationToken cancellationToken = default
        )
        {
            var manifestUrl = $"{_baseUrl}/{manifestBundleName}";

            // Do NOT cache the master manifest with a fixed hash, so you always fetch the latest version
            using var request = UnityWebRequestAssetBundle.GetAssetBundle(manifestUrl);
            var op = request.SendWebRequest();
            while (!op.isDone)
            {
                onProgress?.Invoke(op.progress, $"Downloading manifest bundle: {manifestBundleName}");
                await UniTask.Delay(100, cancellationToken: cancellationToken);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new Exception($"Failed to load master manifest: {request.error}");
            }

            onProgress?.Invoke(1.0f, $"Loaded manifest bundle: {manifestBundleName}");
            var manifestBundle = DownloadHandlerAssetBundle.GetContent(request);

            // The asset inside is always named "AssetBundleManifest"
            var assetReq = manifestBundle.LoadAssetAsync<AssetBundleManifest>("AssetBundleManifest");
            while (!assetReq.isDone)
            {
                onProgress?.Invoke(assetReq.progress, $"Loading manifest asset from bundle: {manifestBundleName}");
                await UniTask.Delay(100, cancellationToken: cancellationToken);
            }

            if (assetReq.asset == null || (_manifest = assetReq.asset as AssetBundleManifest) == null)
            {
                throw new Exception("Failed to load AssetBundleManifest from the manifest bundle.");
            }
            
            onProgress?.Invoke(1.0f, $"Loaded manifest asset from bundle: {manifestBundleName}");
            // Unload the wrapper bundle (false keeps the _manifest object alive in memory)
            await manifestBundle.UnloadAsync(false).ToUniTask(cancellationToken: cancellationToken);
        }

        /// <summary>
        /// 2. Load a target bundle along with all its required dependencies and exact Hash128 versions.
        /// </summary>
        public async UniTask<AssetBundle> LoadBundleWithDependenciesAsync(
            string targetBundleName,
            Action<float, string>? onProgress = null,
            CancellationToken cancellationToken = default
        )
        {
            if (_manifest == null)
            {
                throw new Exception("Master manifest is not loaded yet!");
            }

            // Get all direct and indirect dependencies in proper load order
            string[] dependencies = _manifest.GetAllDependencies(targetBundleName);
            var loadedDeps = new List<string>();

            try
            {
                // 1. Download and mount every dependency bundle FIRST
                foreach (var depName in dependencies)
                {
                    if (depName == targetBundleName)
                    {
                        Debug.LogWarning($"Skipping self-dependency for bundle: {depName}");
                        continue;
                    }
                    if (LoadedAssetBundles.TryGetValue(depName, out var existed))
                    {
                        Debug.LogWarning($"Dependency bundle already loaded: {depName}");
                        loadedDeps.Add(depName);
                        existed.AddReference();
                        continue;
                    }
                    
                    var depHash = _manifest.GetAssetBundleHash(depName);
                    var depBundle = await DownloadSingleBundleAsync(depName, depHash, onProgress, cancellationToken);

                    loadedDeps.Add(depName);
                    LoadedAssetBundles[depName] = new LoadedAssetBundle(depBundle);
                }

                // 2. Now download and mount the main target bundle
                var targetHash = _manifest.GetAssetBundleHash(targetBundleName);
                var mainBundle = await DownloadSingleBundleAsync(targetBundleName, targetHash, onProgress, cancellationToken);
                
                LoadedAssetBundles[targetBundleName] = new LoadedAssetBundle(mainBundle);
                return mainBundle;
            } catch (Exception ex)
            {
                Debug.LogError($"Exception while loading bundle with dependencies: {ex.Message}");
                // Unload any previously loaded dependencies before returning
                foreach (var deps in loadedDeps)
                    await UnloadBundleAsync(deps);
                throw;
            }
        }

        private async UniTask<AssetBundle> DownloadSingleBundleAsync(string bundleName, Hash128 hash, Action<float, string>? onProgress = null, CancellationToken cancellationToken = default)
        {
            var url = $"{_baseUrl}/{bundleName}";

            // Passing 'hash' automatically checks local disk cache and downloads only if missing/updated
            using var request = UnityWebRequestAssetBundle.GetAssetBundle(url, hash, crc: 0);
            var op = request.SendWebRequest();
            while (!op.isDone)
            {
                onProgress?.Invoke(op.progress, $"Downloading bundle: {bundleName}");
                await UniTask.Delay(100, cancellationToken: cancellationToken);
            }

            if (request.result == UnityWebRequest.Result.Success)
            {
                onProgress?.Invoke(1.0f, $"Downloaded bundle: {bundleName}");   
                return DownloadHandlerAssetBundle.GetContent(request);
            }
            
            throw new Exception($"Failed to download {bundleName}: {request.error}");
        }

        private Dictionary<string, LoadedAssetBundle> LoadedAssetBundles { get; } = new();
        
        public async UniTask UnloadBundleAsync(string bundleName)
        {
            if (!LoadedAssetBundles.TryGetValue(bundleName, out var loadedBundle))
            {
                Debug.LogWarning($"Attempted to unload a bundle that is not loaded: {bundleName}");
                return;
            }
            await loadedBundle.ReleaseReference();
            if (loadedBundle.ReferenceCount <= 0)
            {
                LoadedAssetBundles.Remove(bundleName);
            }
        }
    }
    
    public class LoadedAssetBundle
    {
        public LoadedAssetBundle(AssetBundle bundle)
        {
            Bundle = bundle;
            ReferenceCount = 1;
        }

        public AssetBundle Bundle { get; }
        public int ReferenceCount { get; private set; }
        
        public void AddReference()
        {
            ReferenceCount++;
        }
        
        public async UniTask ReleaseReference()
        {
            ReferenceCount--;
            if (ReferenceCount <= 0)
            {
                await Bundle.UnloadAsync(true).ToUniTask();
            }
        }
    }
}


