using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Frameworks.Scripts.Utils
{
    public class HttpDownloader
    {
        public async UniTask DownloadAndSave(
            string url, 
            string storePath,
            CancellationToken cancellationToken = default)
        {
            var savePath = Path.Combine(Application.persistentDataPath, storePath);
            var directory = Path.GetDirectoryName(savePath);
            if (directory == null)
            {
                throw new Exception($"Invalid resource save path: {savePath}");
            }
            
            Directory.CreateDirectory(directory);
            using var uwr = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET);
            uwr.downloadHandler = new DownloadHandlerFile(savePath);
            await uwr.SendWebRequest().WithCancellation(cancellationToken);
            Debug.Log($"Saved resource to: {savePath}");
        }
        
        public async UniTask DownloadAndSaveWithProgress(
            string url, 
            string storePath,
            Action<float> onProgress = null,
            CancellationToken cancellationToken = default)
        {
            var savePath = Path.Combine(Application.persistentDataPath, storePath);
            var directory = Path.GetDirectoryName(savePath);
            if (directory == null)
            {
                throw new Exception($"Invalid resource save path: {savePath}");
            }
            
            Directory.CreateDirectory(directory);
            using var uwr = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET);
            uwr.downloadHandler = new DownloadHandlerFile(savePath);
            onProgress?.Invoke(0f);
            
            while (!uwr.isDone)
            {
                onProgress?.Invoke(uwr.downloadProgress);
                await UniTask.Delay(100, cancellationToken: cancellationToken);
            }
            
            if (uwr.result != UnityWebRequest.Result.Success)
            {
                throw new Exception($"Download resource failed: {uwr.error}");
            }

            Debug.Log($"Saved resource to: {savePath}");
            onProgress?.Invoke(1f);
        }
    }
}