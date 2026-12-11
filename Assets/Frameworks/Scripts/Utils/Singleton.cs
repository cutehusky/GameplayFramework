using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Frameworks.Scripts.Utils
{
    public interface ISingleton
    {
        public void OnInstanceInitialize();

        public void OnInstanceDestroy();
    }
    
    public abstract class AutoRegisterGlobalSingletonBase : MonoBehaviour, ISingleton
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
    
    public abstract class AutoRegisterSceneSingletonBase : MonoBehaviour, ISingleton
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
                if (!type.IsSubclassOf(typeof(AutoRegisterGlobalSingletonBase)) || type.IsAbstract) 
                    continue;
                var instance = FindFirstObjectByType(type) as AutoRegisterGlobalSingletonBase;
                if (instance == null)
                {
                    var gameObject = new GameObject(type.Name);
                    instance = gameObject.AddComponent(type) as AutoRegisterGlobalSingletonBase;
                    instance!.Initialize();
                }
            }
            
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                var sceneSingletonTypes = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(assembly => assembly.GetTypes())
                    .Where(type => type.IsSubclassOf(typeof(AutoRegisterSceneSingletonBase)) && !type.IsAbstract);
                foreach (var type in sceneSingletonTypes)
                {
                    var instance = FindFirstObjectByType(type) as AutoRegisterSceneSingletonBase;
                    if (instance == null)
                    {
                        var gameObject = new GameObject(type.Name);
                        instance = gameObject.AddComponent(type) as AutoRegisterSceneSingletonBase;
                        instance!.Initialize();
                    }
                }
            };
        }
    }
    
    public abstract class AutoRegisterGlobalSingleton<T> : AutoRegisterGlobalSingletonBase where T : AutoRegisterGlobalSingleton<T>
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
    
    public abstract class AutoRegisterSceneSingleton<T> : AutoRegisterSceneSingletonBase where T : AutoRegisterSceneSingleton<T>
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
    
    public abstract class GlobalSingleton<T> : MonoBehaviour where T : GlobalSingleton<T>
    {
        private static T _instance;
        private static readonly object Lock = new();

        public static T Instance => _instance;
        
        public virtual void OnInstanceInitialize()
        {
            // Optional method to be overridden by derived classes for additional initialization logic
        }

        public virtual void OnInstanceDestroy()
        {
            // Optional method to be overridden by derived classes for additional cleanup logic
        }
        
        public virtual void Awake()
        {
            lock (Lock)
            {
                if (_instance == null)
                {
                    _instance = (T)this;
                    OnInstanceInitialize();
                    DontDestroyOnLoad(gameObject);
                }
                else if (_instance != this)
                {
                    Destroy(gameObject); // remove duplicate instances
                }
            }
        }
        
        public virtual void OnDestroy()
        {
            lock (Lock)
            {
                if (_instance == this)
                {
                    OnInstanceDestroy();
                    _instance = null; // clear the instance reference when the singleton is destroyed
                }
            }
        }
    }
    
    
    public abstract class SceneSingleton<T> : MonoBehaviour where T : SceneSingleton<T>, ISingleton
    {
        private static T _instance;
        private static readonly object Lock = new();
        
        public virtual void OnInstanceInitialize()
        {
            // Optional method to be overridden by derived classes for additional initialization logic
        }

        public virtual void OnInstanceDestroy()
        {
            // Optional method to be overridden by derived classes for additional cleanup logic
        }

        public static T Instance => _instance;
        
        public virtual void Awake()
        {
            lock (Lock)
            {
                if (_instance == null)
                {
                    _instance = (T)this;
                    OnInstanceInitialize();
                }
                else if (_instance != this)
                {
                    Destroy(gameObject); // remove duplicate instances
                }
            }
        }
        
        public virtual void OnDestroy()
        {
            lock (Lock)
            {
                if (_instance == this)
                {
                    OnInstanceDestroy();
                    _instance = null; // clear the instance reference when the singleton is destroyed
                }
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