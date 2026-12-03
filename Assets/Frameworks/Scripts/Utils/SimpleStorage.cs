using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Frameworks.Scripts.Utils
{
    public class SimpleStorage
    {
        public static async UniTask SaveString(string fileName, string content)
        {
            var path = System.IO.Path.Combine(Application.persistentDataPath, fileName);
            await System.IO.File.WriteAllTextAsync(path, content);
        }
        
        public static async UniTask SaveObject<T>(string fileName, T obj)
        {
            var json = JsonUtility.ToJson(obj);
            await SaveString(fileName, json);
        }
        
        public static bool Remove(string fileName)
        {
            var path = System.IO.Path.Combine(Application.persistentDataPath, fileName);
            if (!System.IO.File.Exists(path)) 
                return false;
            System.IO.File.Delete(path);
            return true;
        }
        

        public static async UniTask<string> LoadString(string fileName)
        {
            var path = System.IO.Path.Combine(Application.persistentDataPath, fileName);
            return await System.IO.File.ReadAllTextAsync(path);
        }

        public static async UniTask<T> LoadObject<T>(string fileName)
        {
            var json = await LoadString(fileName);
            return JsonUtility.FromJson<T>(json);
        }
    }
}