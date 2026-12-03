using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public class StreamingAssetReader
    {
        public static async UniTask<string> ReadTextFileAsync(
            string relativePath,
            CancellationToken cancellationToken = default)
        {
            var fullPath = Path.Combine(Application.streamingAssetsPath, relativePath);
            if (fullPath.Contains("://") || fullPath.Contains(":///"))
            {
                using var www = UnityWebRequest.Get(fullPath);
                await www.SendWebRequest().WithCancellation(cancellationToken);
                if (www.result == UnityWebRequest.Result.Success) 
                    return www.downloadHandler.text;
                throw new Exception($"Failed to read streaming asset at {fullPath}: {www.error}");
            }

            return await File.ReadAllTextAsync(fullPath, cancellationToken);
        }
        
        public static async UniTask<byte[]> ReadBinaryFileAsync(
            string relativePath,
            CancellationToken cancellationToken = default)
        {
            var fullPath = Path.Combine(Application.streamingAssetsPath, relativePath);
            if (fullPath.Contains("://") || fullPath.Contains(":///"))
            {
                using var www = UnityWebRequest.Get(fullPath);
                await www.SendWebRequest().WithCancellation(cancellationToken);
                if (www.result == UnityWebRequest.Result.Success) 
                    return www.downloadHandler.data;
                throw new Exception($"Failed to read streaming asset at {fullPath}: {www.error}");
            }

            return await File.ReadAllBytesAsync(fullPath, cancellationToken);
        }
    }
}