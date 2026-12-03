using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Frameworks.Scripts.Utils
{
    public abstract class GlobalSingletonBase : MonoBehaviour
    {
        public abstract void Initialize();
        
        public virtual void OnInstanceInitialize()
        {
            // Optional method to be overridden by derived classes for additional initialization logic
        }

        public virtual void OnInstanceDestroy()
        {
            // Optional method to be overridden by derived classes for additional cleanup logic
        }
    }
    
    public abstract class SceneSingletonBase : MonoBehaviour
    {
        public abstract void Initialize();
        
        public virtual void OnInstanceInitialize()
        {
            // Optional method to be overridden by derived classes for additional initialization logic
        }
        
        public virtual void OnInstanceDestroy()
        {
            // Optional method to be overridden by derived classes for additional cleanup logic
        }
    }
    
    public class SingletonManager: Object
    {
        [RuntimeInitializeOnLoadMethod(
            RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var singletonTypes = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(assembly => assembly.GetTypes());
            foreach (var type in singletonTypes)
            {
                if (!type.IsSubclassOf(typeof(GlobalSingletonBase)) || type.IsAbstract) 
                    continue;
                var instance = FindFirstObjectByType(type) as GlobalSingletonBase;
                if (instance == null)
                {
                    var gameObject = new GameObject(type.Name);
                    instance = gameObject.AddComponent(type) as GlobalSingletonBase;
                    instance!.Initialize();
                }
            }
            
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                var sceneSingletonTypes = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(assembly => assembly.GetTypes())
                    .Where(type => type.IsSubclassOf(typeof(SceneSingletonBase)) && !type.IsAbstract);
                foreach (var type in sceneSingletonTypes)
                {
                    var instance = FindFirstObjectByType(type) as SceneSingletonBase;
                    if (instance == null)
                    {
                        var gameObject = new GameObject(type.Name);
                        instance = gameObject.AddComponent(type) as SceneSingletonBase;
                        instance!.Initialize();
                    }
                }
            };
        }
    }
    
    public abstract class GlobalSingleton<T> : GlobalSingletonBase where T : GlobalSingleton<T>
    {
        public static T Instance { get; private set; }

        public sealed override void Initialize()
        {
            if (Instance == null)
            {
                Instance = (T)this;
                DontDestroyOnLoad(gameObject);
                OnInstanceInitialize();
            }
        }
        
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this); // remove duplicate component instances
            }
            Initialize();
        }
        
        private void OnDestroy()
        {
            if (Instance == this)
            {
                OnInstanceDestroy();
                Instance = null; // clear the instance reference when the singleton is destroyed
            }
        }
    }
    
    public abstract class SceneSingleton<T> : SceneSingletonBase where T : SceneSingleton<T>
    {
        public static T Instance { get; private set; }
        
        public sealed override void Initialize()
        {
            if (Instance == null)
            {
                Instance = (T)this;
                OnInstanceInitialize();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this); // remove duplicate component instances
            }
            Initialize();
        }
        
        private void OnDestroy()
        {
            if (Instance == this)
            {
                OnInstanceDestroy();
                Instance = null; // clear the instance reference when the singleton is destroyed
            }
        }
    }
    
    public abstract class Singleton<T> where T : Singleton<T>, new()
    {
        private static volatile T _instance;
        private static readonly object Lock = new();

        public static T Instance
        {
            get
            {
                if (_instance != null)
                    return _instance;
                lock (Lock)
                {
                    if (_instance != null) 
                        return _instance;
                    _instance = new T();
                }
                return _instance;
            }
        }
    }
}