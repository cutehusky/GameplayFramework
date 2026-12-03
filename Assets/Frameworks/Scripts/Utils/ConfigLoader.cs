using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class ConfigLoader
    {
        public static async Task<T> LoadConfigFromAsset<T>(
            string configPath, 
            CancellationToken cancellationToken = default
        ) where T : class
        {
            var configAsset = await Addressables.LoadAssetAsync<TextAsset>(configPath).WithCancellation(cancellationToken);
            if (configAsset == null)
                throw new Exception($"Failed to load config asset at path: {configPath}");
            
            var configJson = configAsset.text;
            var configObject = JsonUtility.FromJson<T>(configJson);
            return configObject ?? throw new Exception($"Failed to deserialize config JSON at path: {configPath}");
        }
        
        public static async Task<T> LoadConfigFromServer<T>(
            string configUrl, 
            CancellationToken cancellationToken = default
            ) where T : class
        {
            return await RestApiClient.Instance.GetAsync<T>(configUrl, cancellationToken: cancellationToken);
        }
    }
}