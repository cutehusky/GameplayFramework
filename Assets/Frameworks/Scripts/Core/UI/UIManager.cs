using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;

namespace Frameworks.Scripts.Core.UI
{
    public class UIManager : GlobalSingleton<UIManager>
    {
        public override void OnInstanceInitialize()
        {
            Debug.Log("UIManager instance initialized.");
            if (entryPage != null)
            {
                ShowPage(entryPage);
            }
        }

        public override void OnInstanceDestroy()
        {
            Debug.Log("UIManager instance destroyed.");
        }
        
        public readonly Stack<GameObject> PageStack = new ();

        [SerializeField] 
        public GameObject entryPage; // Reference directly to the entry page prefab
        
        [Serializable]
        public struct Entry
        {
            public string key;
            public AssetReferenceGameObject address;
            public GameObject prefab;
        }

        [SerializeField] private List<Entry> pageRegistry = new();

        
        [SerializeField] 
        public Canvas canvas;
        [SerializeField]
        public EventSystem eventSystem;

        public void PopPage()
        {
            if (PageStack.Count > 0)
            {
                var page = PageStack.Pop();
                if (page != null)
                {
                    Destroy(page);
                }
            }
        }
        
        public GameObject GetTopPage()
        {
            if (PageStack.Count > 0)
            {
                return PageStack.Peek();
            }
            return null;
        }

        public async UniTask<GameObject> ShowPage(
            string pageName,
            bool replaceCurrent = false
        )
        {
            foreach (var entry in pageRegistry.Where(entry => entry.key == pageName))
            {
                if (entry.prefab != null)
                {
                    return ShowPage(entry.prefab, replaceCurrent);
                }
                if (entry.address != null)
                {
                    return await ShowPage(entry.address, replaceCurrent);
                }
                throw new Exception($"Page entry for '{pageName}' has neither a prefab nor an addressable reference.");
            }
            throw new Exception($"Page not found in registry: {pageName}");
        }
        
        public async UniTask<GameObject> ShowPage(
            AssetReferenceGameObject page,
            bool replaceCurrent = false
        )
        {
            if (!page.RuntimeKeyIsValid()) 
                throw new Exception($"Invalid page reference: {page}");

            var currentPage = replaceCurrent ? GetTopPage() : null;
            var handle = Addressables.InstantiateAsync(page, canvas.transform);
            GameObject instance;
            try
            {
                instance = await handle.ToUniTask();
            }
            catch
            {
                if (handle.IsValid())
                    Addressables.Release(handle);
                throw;
            }

            if (currentPage != null && GetTopPage() == currentPage)
                PopPage();

            PageStack.Push(instance);
            return instance;
        }
        
        // Shows a page that builds its own UI in code (no prefab): creates a full-screen object on the
        // canvas and adds the page component, which binds in Awake.
        public TPage ShowPage<TPage>(bool replaceCurrent = false) where TPage : UIViewBase
        {
            var instance = new GameObject(typeof(TPage).Name, typeof(RectTransform));
            instance.layer = canvas.gameObject.layer;
            var rect = (RectTransform)instance.transform;
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var page = instance.AddComponent<TPage>();

            if (replaceCurrent)
                PopPage();

            PageStack.Push(instance);
            return page;
        }

        public GameObject ShowPage(
            GameObject page,
            bool replaceCurrent = false
        )
        {
            var instance = Instantiate(page, canvas.transform);
            if (replaceCurrent)
                PopPage();

            PageStack.Push(instance);
            return instance;
        }
    }
}
