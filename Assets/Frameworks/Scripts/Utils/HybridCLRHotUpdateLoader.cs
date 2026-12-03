using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using HybridCLR;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Frameworks.Scripts.Utils
{
    public class HybridClrHotUpdateLoader
    {
        public const string AotMetaAssemblyFilesLabel = "AOTMetaAssembly";
        public const string HotUpdateDllAddress = "HotUpdate.dll.bytes";

        public static async UniTask LoadHotUpdateAndRunAsync(
            CancellationToken cancellationToken = default
        )
        {
            // 1. Load supplemental AOT metadata FIRST (required for AOT generics like List<HotUpdateClass>)
            // await LoadMetadataForAotAssembliesAsync(cancellationToken);

            // 2. Load the hot-update assembly
            await LoadHotUpdateAssemblyAsync(cancellationToken);
        }

        private static async UniTask LoadMetadataForAotAssembliesAsync(
            CancellationToken cancellationToken = default)
        {
            AsyncOperationHandle<IList<TextAsset>> handle = default;
            IList<TextAsset> aotMetaAssemblyFiles = null;
            try
            {
                handle = Addressables.LoadAssetsAsync<TextAsset>(AotMetaAssemblyFilesLabel);
                aotMetaAssemblyFiles = await handle.ToUniTask(cancellationToken: cancellationToken);
                foreach (var aotDll in aotMetaAssemblyFiles)
                {
                    if (aotDll == null)
                    {
                        throw new Exception("Failed to load AOT metadata assembly: null asset");
                    }
                    var err = RuntimeApi.LoadMetadataForAOTAssembly(
                        aotDll.bytes,
                        HomologousImageMode.SuperSet
                    );
                    Debug.Log($"[HybridCLR] LoadMetadataForAOTAssembly: {aotDll.name} -> {err}");
                    if (err == 0) 
                        continue;
                    throw new Exception($"Failed to load AOT metadata assembly: {aotDll.name}, error code: {err}");
                }
            }
            finally
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
                if (aotMetaAssemblyFiles != null)
                {
                    foreach (var aotDll in aotMetaAssemblyFiles)
                    {
                        if (aotDll != null)
                        {
                            Addressables.Release(aotDll);
                        }
                    }
                }
            }
        }

        private static async UniTask<Assembly> LoadHotUpdateAssemblyAsync(
            CancellationToken cancellationToken = default)
        {
    #if UNITY_EDITOR
            // In the Unity Editor, your HotUpdate asmdef is already compiled and loaded automatically.
            // Calling Assembly.Load again in Editor will create duplicate types and break things!
            return AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "HotUpdate");
    #else
    AsyncOperationHandle<TextAsset> handle = default;
    TextAsset dllAsset = null;
    try
    {
        handle = Addressables.LoadAssetAsync<TextAsset>(HotUpdateDllAddress);
        dllAsset = await handle.ToUniTask(cancellationToken: cancellationToken);
        if (dllAsset == null)
            throw new Exception($"Failed to load hot update assembly: {HotUpdateDllAddress}");
        var hotUpdateAss = Assembly.Load(dllAsset.bytes);
        if (hotUpdateAss == null)
            throw new Exception($"Failed to load hot update assembly: {HotUpdateDllAddress}");
        Debug.Log($"[HybridCLR] Loaded hot update assembly: {hotUpdateAss.FullName}");
        return hotUpdateAss;
    }
    finally
    {
        if (handle.IsValid())
        {
            Addressables.Release(handle);
        }
        if (dllAsset != null)
        {
            Addressables.Release(dllAsset);
        }
    }
            
    #endif
        }
    }
}