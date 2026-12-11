using System.Collections.Generic;
using Frameworks.Scripts.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Editor
{
    // One-off migration of the social pages' lists from a plain ScrollRect (rows instantiated into its content)
    // to LoopVerticalScrollRect + PagedListView (recycled rows, loaded page by page).
    // Per page prefab: replaces the list's ScrollRect (the one whose content holds the page's "emptyLabel") with a
    // LoopVerticalScrollRect keeping its settings, adds a PagedListView and assigns it to the page's "list" field,
    // moves the empty label out of the content (LoopScrollRect owns every child of it) and adds a hidden
    // "Loading more…" label at the bottom of the list. Pages already migrated are skipped, so it can run again.
    [InitializeOnLoad]
    public static class PagedListPrefabMigration
    {
        // The pages' code needs these prefab changes (the list and sort button fields), so the editor applies
        // them by itself after scripts reload when a page still lacks them. Both steps skip pages already done.
        static PagedListPrefabMigration()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                    return;
                if (AnyPageMissing(PagePrefabs, "list"))
                    MigrateAll();
                if (AnyPageMissing(SortablePagePrefabs, "sortButton"))
                    AddSortButtons();
            };
        }

        private static bool AnyPageMissing(IEnumerable<string> paths, string field)
        {
            foreach (var path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var page = prefab == null ? null : FindPage(prefab);
                if (page != null && new SerializedObject(page).FindProperty(field) is { objectReferenceValue: null })
                    return true;
            }
            return false;
        }

        private static readonly string[] PagePrefabs =
        {
            "Assets/Frameworks/Prefabs/Pages/SocialPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/BlockedPlayersPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/FriendRequestsPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/GroupsPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/GroupInboxPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/GroupDetailPage.prefab",
        };

        [MenuItem("Tools/Gameplay Framework/Migrate Social Lists To LoopScrollRect")]
        public static void MigrateAll()
        {
            var report = new List<string>();
            foreach (var path in PagePrefabs)
                report.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: {Migrate(path)}");
            AssetDatabase.SaveAssets();
            Debug.Log("PagedList prefab migration\n" + string.Join("\n", report));
        }

        // Pages whose lists can be sorted; each gets a "Sort: …" button (a copy of its Refresh button) assigned to
        // BackendPage.sortButton. Pages that already have one are skipped.
        private static readonly string[] SortablePagePrefabs =
        {
            "Assets/Frameworks/Prefabs/Pages/SocialPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/BlockedPlayersPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/FriendRequestsPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/GroupsPage.prefab",
            "Assets/Frameworks/Prefabs/Pages/GroupDetailPage.prefab",
        };

        [MenuItem("Tools/Gameplay Framework/Add Sort Buttons To Social Pages")]
        public static void AddSortButtons()
        {
            var report = new List<string>();
            foreach (var path in SortablePagePrefabs)
                report.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: {AddSortButton(path)}");
            AssetDatabase.SaveAssets();
            Debug.Log("Sort button migration\n" + string.Join("\n", report));
        }

        private static string AddSortButton(string path)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var page = FindPage(root);
                if (page == null)
                    return "no page component found";
                var pageObject = new SerializedObject(page);
                var sortProperty = pageObject.FindProperty("sortButton");
                if (sortProperty == null)
                    return "page has no 'sortButton' field";
                if (sortProperty.objectReferenceValue != null)
                    return "already has a sort button";
                if (pageObject.FindProperty("refreshButton")?.objectReferenceValue is not Button refresh)
                    return "page has no refreshButton to copy";

                var refreshRect = (RectTransform)refresh.transform;
                var parent = refreshRect.parent;
                var clone = Object.Instantiate(refresh.gameObject, parent);
                clone.name = "SortButton";
                var button = clone.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();
                var label = clone.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    label.text = "Sort";
                    label.enableAutoSizing = true;
                    label.fontSizeMax = label.fontSize;
                    label.fontSizeMin = Mathf.Min(10f, label.fontSize);
                }

                // Just before Refresh: a layout group places it; otherwise it goes left of Refresh, a bit wider.
                clone.transform.SetSiblingIndex(refreshRect.GetSiblingIndex());
                var rect = (RectTransform)clone.transform;
                var element = clone.GetComponent<LayoutElement>();
                var width = Mathf.Max(refreshRect.rect.width * 1.6f, 150f);
                if (parent.GetComponent<HorizontalOrVerticalLayoutGroup>() != null)
                {
                    if (element != null && element.preferredWidth > 0)
                        element.preferredWidth = Mathf.Max(element.preferredWidth * 1.6f, 150f);
                }
                else
                {
                    var refreshLeft = refreshRect.localPosition.x - refreshRect.rect.width * refreshRect.pivot.x;
                    rect.pivot = new Vector2(1f, refreshRect.pivot.y);
                    rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                    var position = rect.localPosition;
                    position.x = refreshLeft - 12f;
                    position.y = refreshRect.localPosition.y;
                    rect.localPosition = position;
                }

                sortProperty.objectReferenceValue = button;
                pageObject.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return "added";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string Migrate(string path)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var page = FindPage(root);
                if (page == null)
                    return "no page component found";
                var pageObject = new SerializedObject(page);
                var listProperty = pageObject.FindProperty("list");
                if (listProperty == null)
                    return "page has no 'list' field";
                if (listProperty.objectReferenceValue != null)
                    return "already migrated";
                var emptyLabel = pageObject.FindProperty("emptyLabel")?.objectReferenceValue as TMP_Text;
                if (emptyLabel == null)
                    return "page has no emptyLabel";

                ScrollRect scroll = null;
                foreach (var candidate in root.GetComponentsInChildren<ScrollRect>(true))
                    if (candidate.content != null && emptyLabel.transform.IsChildOf(candidate.content))
                        scroll = candidate;
                if (scroll == null)
                    return "no ScrollRect whose content holds the empty label";

                var host = scroll.gameObject;
                var content = scroll.content;
                var viewport = scroll.viewport;
                var scrollbar = scroll.verticalScrollbar;
                var scrollbarVisibility = scroll.verticalScrollbarVisibility;
                var scrollbarSpacing = scroll.verticalScrollbarSpacing;
                var movementType = scroll.movementType;
                var elasticity = scroll.elasticity;
                var inertia = scroll.inertia;
                var decelerationRate = scroll.decelerationRate;
                var sensitivity = scroll.scrollSensitivity;
                Object.DestroyImmediate(scroll, true);

                var loop = host.AddComponent<LoopVerticalScrollRect>();
                loop.content = content;
                loop.viewport = viewport;
                loop.horizontal = false;
                loop.vertical = true;
                loop.verticalScrollbar = scrollbar;
                loop.verticalScrollbarVisibility = scrollbarVisibility switch
                {
                    ScrollRect.ScrollbarVisibility.AutoHide => LoopScrollRectBase.ScrollbarVisibility.AutoHide,
                    ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport =>
                        LoopScrollRectBase.ScrollbarVisibility.AutoHideAndExpandViewport,
                    _ => LoopScrollRectBase.ScrollbarVisibility.Permanent,
                };
                loop.verticalScrollbarSpacing = scrollbarSpacing;
                loop.movementType = movementType switch
                {
                    ScrollRect.MovementType.Unrestricted => LoopScrollRectBase.MovementType.Unrestricted,
                    ScrollRect.MovementType.Clamped => LoopScrollRectBase.MovementType.Clamped,
                    _ => LoopScrollRectBase.MovementType.Elastic,
                };
                loop.elasticity = elasticity;
                loop.inertia = inertia;
                loop.decelerationRate = decelerationRate;
                loop.scrollSensitivity = sensitivity;

                // LoopVerticalScrollRect needs the content's pivot and anchors at the top.
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0.5f, 1f);
                content.anchoredPosition = Vector2.zero;
                if (content.GetComponent<VerticalLayoutGroup>() == null)
                {
                    var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
                    layout.childControlWidth = true;
                    layout.childControlHeight = true;
                    layout.childForceExpandWidth = true;
                    layout.childForceExpandHeight = false;
                }
                var fitter = content.GetComponent<ContentSizeFitter>();
                if (fitter == null)
                    fitter = content.gameObject.AddComponent<ContentSizeFitter>();
                fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // The content may only hold rows now: the labels go on the viewport, over the list.
                var overlayParent = viewport != null ? viewport : (RectTransform)host.transform;
                PlaceOverlay((RectTransform)emptyLabel.transform, overlayParent, top: true);
                for (var i = content.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(content.GetChild(i).gameObject, true);

                var loadingMore = Object.Instantiate(emptyLabel.gameObject, overlayParent);
                loadingMore.name = "LoadingMore";
                var loadingText = loadingMore.GetComponent<TMP_Text>();
                loadingText.text = "Loading more…";
                loadingText.raycastTarget = false;
                PlaceOverlay((RectTransform)loadingMore.transform, overlayParent, top: false);
                loadingMore.SetActive(false);

                var view = host.AddComponent<PagedListView>();
                var viewObject = new SerializedObject(view);
                viewObject.FindProperty("scrollRect").objectReferenceValue = loop;
                viewObject.FindProperty("loadingMoreIndicator").objectReferenceValue = loadingMore;
                viewObject.ApplyModifiedPropertiesWithoutUndo();

                listProperty.objectReferenceValue = view;
                pageObject.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, path);
                return "migrated";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // A label laid over the list: across its width, at the top (empty label) or the bottom (loading more).
        private static void PlaceOverlay(RectTransform label, RectTransform parent, bool top)
        {
            label.SetParent(parent, false);
            var element = label.GetComponent<LayoutElement>();
            if (element == null)
                element = label.gameObject.AddComponent<LayoutElement>();
            element.ignoreLayout = true;
            var y = top ? 1f : 0f;
            label.anchorMin = new Vector2(0f, y);
            label.anchorMax = new Vector2(1f, y);
            label.pivot = new Vector2(0.5f, y);
            label.anchoredPosition = new Vector2(0f, top ? -16f : 8f);
            label.sizeDelta = new Vector2(-32f, top ? 80f : 32f);
            label.SetAsLastSibling();
        }

        private static MonoBehaviour FindPage(GameObject root)
        {
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null && new SerializedObject(behaviour).FindProperty("list") != null &&
                    behaviour.GetType().Namespace == "Frameworks.Scripts.Core.Social")
                    return behaviour;
            return null;
        }
    }
}
