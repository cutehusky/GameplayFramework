using System.Collections.Generic;
using System.Linq;
using Frameworks.Scripts.Core.Chat;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Frameworks.Editor
{
    // Builds the chat UI from the existing social prefabs, so it matches their style:
    // - ChatRoomRow / ChatMessageRow from BlockedPlayerRow;
    // - ChatsPage / ChatRoomPage from BlockedPlayersPage (ChatRoomPage also gets the Groups page's search bar as
    //   its composer, and a vertically flipped list so the newest message sits at the bottom);
    // - "Chats" on the home page, "Message" on player profiles and "Chat" on group pages (copies of buttons
    //   already there);
    // - UIManager page registry entries in the bootstrap scene.
    // Runs by itself after scripts reload while any of that is missing; each step skips what already exists, so
    // prefabs you have edited are left alone. Delete a chat prefab to have it rebuilt.
    [InitializeOnLoad]
    public static class ChatPrefabBuilder
    {
        private const string RowsFolder = "Assets/Frameworks/Prefabs/Rows/";
        private const string PagesFolder = "Assets/Frameworks/Prefabs/Pages/";
        private const string RoomRowPath = RowsFolder + "ChatRoomRow.prefab";
        private const string MessageRowPath = RowsFolder + "ChatMessageRow.prefab";
        private const string ChatsPagePath = PagesFolder + "ChatsPage.prefab";
        private const string ChatRoomPagePath = PagesFolder + "ChatRoomPage.prefab";
        private const string SourceRowPath = RowsFolder + "BlockedPlayerRow.prefab";
        private const string SourcePagePath = PagesFolder + "BlockedPlayersPage.prefab";
        private const string ComposerSourcePath = PagesFolder + "GroupsPage.prefab";
        private const string BootstrapScenePath = "Assets/Scenes/BooststrapScene.unity";

        private static readonly (string Path, string SourceField, string Field, string Name, string Text, bool Before)[]
            EntryButtons =
            {
                (PagesFolder + "HomePage.prefab", "groupsButton", "chatsButton", "ChatsButton", "Chats", false),
                (PagesFolder + "PlayerProfilePage.prefab", "refreshButton", "messageButton", "MessageButton",
                    "Message", true),
                (PagesFolder + "GroupDetailPage.prefab", "inviteOpenButton", "chatButton", "ChatButton", "Chat", true),
                (RowsFolder + "FriendRow.prefab", "noteButton", "chatButton", "ChatButton", "Chat", true),
                (RowsFolder + "PlayerSearchRow.prefab", "addFriendButton", "chatButton", "ChatButton", "Chat", true),
                (RowsFolder + "GroupRow.prefab", "joinButton", "chatButton", "ChatButton", "Chat", true),
            };

        static ChatPrefabBuilder()
        {
            EditorApplication.delayCall += BuildIfMissing;
            // Scene changes made in Play Mode are discarded, so the registry step waits for it to end.
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode)
                    EditorApplication.delayCall += BuildIfMissing;
            };
        }

        private static void BuildIfMissing()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;
            if (IsMissingAnything())
                BuildAll();
        }

        private static bool IsMissingAnything()
        {
            if (new[] { RoomRowPath, MessageRowPath, ChatsPagePath, ChatRoomPagePath }
                .Any(path => AssetDatabase.LoadAssetAtPath<GameObject>(path) == null))
                return true;
            foreach (var entry in EntryButtons)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.Path);
                var page = prefab == null ? null : FindOwner(prefab, entry.Field);
                if (page != null && new SerializedObject(page).FindProperty(entry.Field) is { objectReferenceValue: null })
                    return true;
            }
            return !RegistryHasChatPages();
        }

        [MenuItem("Tools/Gameplay Framework/Build Chat Pages")]
        public static void BuildAll()
        {
            var report = new List<string>();
            var sourcePage = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePagePath);
            var sourcePageComponent = sourcePage == null ? null : FindPage(sourcePage);
            if (sourcePageComponent == null ||
                new SerializedObject(sourcePageComponent).FindProperty("list")?.objectReferenceValue == null)
            {
                Debug.LogWarning("Chat pages not built yet: BlockedPlayersPage hasn't been migrated to " +
                                 "PagedListView. Run Tools > Gameplay Framework > Migrate Social Lists To " +
                                 "LoopScrollRect first.");
                return;
            }

            report.Add("ChatRoomRow: " + BuildRow<ChatRoomRow>(RoomRowPath, SetUpRoomRow));
            report.Add("ChatMessageRow: " + BuildRow<ChatMessageRow>(MessageRowPath, SetUpMessageRow));
            AssetDatabase.SaveAssets();
            report.Add("ChatsPage: " + BuildPage<ChatsPage>(ChatsPagePath, RoomRowPath, SetUpChatsPage));
            report.Add("ChatRoomPage: " + BuildPage<ChatRoomPage>(ChatRoomPagePath, MessageRowPath, SetUpChatRoomPage));
            foreach (var entry in EntryButtons)
                report.Add($"{System.IO.Path.GetFileNameWithoutExtension(entry.Path)}.{entry.Field}: " +
                           AddEntryButton(entry.Path, entry.SourceField, entry.Field, entry.Name, entry.Text,
                               entry.Before));
            AssetDatabase.SaveAssets();
            report.Add("UIManager registry: " + RegisterPages());
            Debug.Log("Chat UI build\n" + string.Join("\n", report));
        }

        // ---- Rows ----

        private delegate void RowSetUp(GameObject root, SerializedObject row, Button actionButton);

        private static string BuildRow<TRow>(string path, RowSetUp setUp) where TRow : ListRow
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
                return "exists";
            var root = PrefabUtility.LoadPrefabContents(SourceRowPath);
            try
            {
                var source = root.GetComponent<BlockedPlayerRow>();
                if (source == null)
                    return "BlockedPlayerRow has no BlockedPlayerRow component";
                var sourceObject = new SerializedObject(source);
                var references = new Dictionary<string, Object>();
                foreach (var field in new[] { "avatarLabel", "titleLabel", "detailLabel", "avatarButton" })
                    references[field] = sourceObject.FindProperty(field)?.objectReferenceValue;
                var actionButton = source.UnblockButton;
                Object.DestroyImmediate(source);

                var row = root.AddComponent<TRow>();
                var rowObject = new SerializedObject(row);
                foreach (var (field, value) in references)
                {
                    var property = rowObject.FindProperty(field);
                    if (property != null)
                        property.objectReferenceValue = value;
                }
                root.name = typeof(TRow).Name;
                setUp(root, rowObject, actionButton);
                rowObject.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return "created";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // The whole card opens the chat; the row's own action button goes.
        private static void SetUpRoomRow(GameObject root, SerializedObject row, Button actionButton)
        {
            if (actionButton != null)
                Object.DestroyImmediate(actionButton.gameObject);
            var open = root.GetComponent<Button>();
            if (open == null)
            {
                open = root.AddComponent<Button>();
                open.targetGraphic = root.GetComponent<Graphic>();
                var colors = open.colors;
                colors.highlightedColor = new Color(0.92f, 0.92f, 0.92f, 1f);
                colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
                open.colors = colors;
            }
            row.FindProperty("openButton").objectReferenceValue = open;
        }

        // The action button becomes Edit, plus a copy for Delete; the message text wraps over several lines.
        private static void SetUpMessageRow(GameObject root, SerializedObject row, Button actionButton)
        {
            row.FindProperty("catalog").objectReferenceValue = AssetDatabase.LoadAssetAtPath<PlayerAppearanceCatalog>(
                "Assets/Frameworks/Prefabs/Profile/PlayerAppearanceCatalog.asset");
            if (actionButton != null)
            {
                actionButton.gameObject.name = "EditButton";
                actionButton.SetText("Edit");
                var delete = Object.Instantiate(actionButton.gameObject, actionButton.transform.parent);
                delete.name = "DeleteButton";
                delete.transform.SetSiblingIndex(actionButton.transform.GetSiblingIndex() + 1);
                delete.GetComponent<Button>().SetText("Delete");
                row.FindProperty("editButton").objectReferenceValue = actionButton;
                row.FindProperty("deleteButton").objectReferenceValue = delete.GetComponent<Button>();
            }
            if (row.FindProperty("detailLabel").objectReferenceValue is TMP_Text detail)
            {
                detail.textWrappingMode = TextWrappingModes.Normal;
                detail.overflowMode = TextOverflowModes.Overflow;
                detail.maxVisibleLines = 99999;
            }
        }

        // ---- Pages ----

        private delegate string PageSetUp(GameObject root, SerializedObject page, Component sourcePage);

        private static string BuildPage<TPage>(string path, string rowPath, PageSetUp setUp) where TPage : Component
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
                return "exists";
            var rowPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(rowPath);
            if (rowPrefab == null)
                return "row prefab missing";
            var root = PrefabUtility.LoadPrefabContents(SourcePagePath);
            try
            {
                var source = root.GetComponent<BlockedPlayersPage>();
                if (source == null)
                    return "BlockedPlayersPage has no BlockedPlayersPage component";
                var sourceObject = new SerializedObject(source);
                var references = new Dictionary<string, Object>();
                foreach (var field in new[] { "backButton", "refreshButton", "list", "emptyLabel", "loadingIndicator",
                             "dimWhileLoading" })
                    references[field] = sourceObject.FindProperty(field)?.objectReferenceValue;
                var dimmedAlpha = sourceObject.FindProperty("dimmedAlpha")?.floatValue ?? 0.35f;
                if (sourceObject.FindProperty("sortButton")?.objectReferenceValue is Button sortButton)
                    Object.DestroyImmediate(sortButton.gameObject);

                // The page component was created first in the source, so keep it near the top: remove, then add.
                Object.DestroyImmediate(source);
                var page = root.AddComponent<TPage>();
                var pageObject = new SerializedObject(page);
                foreach (var (field, value) in references)
                {
                    var property = pageObject.FindProperty(field);
                    if (property != null)
                        property.objectReferenceValue = value;
                }
                var alpha = pageObject.FindProperty("dimmedAlpha");
                if (alpha != null)
                    alpha.floatValue = dimmedAlpha;
                // The row prefab's own component (ChatRoomRow / ChatMessageRow), which matches the field's type.
                pageObject.FindProperty("rowPrefab").objectReferenceValue = rowPrefab.GetComponent<ListRow>();
                root.name = typeof(TPage).Name;
                var error = setUp(root, pageObject, page);
                if (error != null)
                    return error;
                pageObject.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return "created";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string SetUpChatsPage(GameObject root, SerializedObject page, Component _)
        {
            SetChildText(root, "Title", "Chats");
            SetChildText(root, "Subtitle", "Your direct and group conversations");
            if (page.FindProperty("emptyLabel").objectReferenceValue is TMP_Text empty)
                empty.text = "No chats yet. Open a player's profile or one of your groups to start one.";
            return null;
        }

        private static string SetUpChatRoomPage(GameObject root, SerializedObject page, Component _)
        {
            var title = FindChild<TMP_Text>(root, "Title");
            page.FindProperty("titleLabel").objectReferenceValue = title;
            page.FindProperty("subtitleLabel").objectReferenceValue = FindChild<TMP_Text>(root, "Subtitle");
            if (title != null)
                title.text = "Chat";
            if (page.FindProperty("emptyLabel").objectReferenceValue is TMP_Text empty)
                empty.text = "No messages yet. Say hello!";

            // Flip the list so item 0 (the newest message) is at the bottom; labels inside it are flipped back
            // (rows are flipped back by ChatRoomPage). The mouse wheel turns the other way in a flipped rect,
            // so its sensitivity is negated.
            if (page.FindProperty("list").objectReferenceValue is not PagedListView list)
                return "the page has no list";
            var listRect = (RectTransform)list.transform;
            listRect.localScale = new Vector3(1f, -1f, 1f);
            if (list.GetComponent<LoopScrollRect>() is { } loop)
            {
                loop.scrollSensitivity = -Mathf.Abs(loop.scrollSensitivity);
                if (loop.viewport != null)
                    UseStencilMask(loop.viewport.gameObject);
            }
            var flipBack = new List<Transform>();
            if (page.FindProperty("emptyLabel").objectReferenceValue is Component emptyLabel)
                flipBack.Add(emptyLabel.transform);
            var loadingMore = new SerializedObject(list).FindProperty("loadingMoreIndicator").objectReferenceValue;
            if (loadingMore is GameObject loadingMoreObject)
                flipBack.Add(loadingMoreObject.transform);
            if (page.FindProperty("loadingIndicator").objectReferenceValue is Component spinner)
                flipBack.Add(spinner.transform);
            foreach (var t in flipBack.Where(t => t != null && t.IsChildOf(listRect)))
                t.localScale = new Vector3(t.localScale.x, -t.localScale.y, t.localScale.z);

            // The composer: a copy of the Groups page's search bar (an input and a button), under the list.
            var groupsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ComposerSourcePath);
            var groupsPage = groupsPrefab == null ? null : FindPage(groupsPrefab);
            if (groupsPage == null ||
                new SerializedObject(groupsPage).FindProperty("searchBar").objectReferenceValue is not GameObject bar)
                return "GroupsPage has no searchBar to copy for the composer";
            var composer = Object.Instantiate(bar, listRect.parent);
            composer.name = "Composer";
            composer.SetActive(true);
            composer.transform.SetSiblingIndex(listRect.GetSiblingIndex() + 1);
            var input = composer.GetComponentInChildren<TMP_InputField>(true);
            var send = composer.GetComponentsInChildren<Button>(true).FirstOrDefault();
            if (input == null || send == null)
                return "the Groups search bar has no input field and button";
            input.name = "MessageInput";
            input.text = string.Empty;
            input.lineType = TMP_InputField.LineType.SingleLine;
            if (input.placeholder is TMP_Text placeholder)
                placeholder.text = "Write a message…";
            send.name = "SendButton";
            send.onClick = new Button.ButtonClickedEvent();
            send.SetText("Send");
            var cancel = Object.Instantiate(send.gameObject, send.transform.parent);
            cancel.name = "CancelEditButton";
            cancel.transform.SetSiblingIndex(send.transform.GetSiblingIndex());
            cancel.GetComponent<Button>().SetText("Cancel");
            cancel.SetActive(false);
            page.FindProperty("messageInput").objectReferenceValue = input;
            page.FindProperty("sendButton").objectReferenceValue = send;
            page.FindProperty("cancelEditButton").objectReferenceValue = cancel.GetComponent<Button>();
            return null;
        }

        // RectMask2D builds its clip rect from the corners of its rect, which has a negative height once the
        // list is flipped, so it hides every row. A stencil Mask clips by the viewport's drawn shape instead.
        public static void UseStencilMask(GameObject viewport)
        {
            var rectMask = viewport.GetComponent<RectMask2D>();
            if (rectMask != null)
                Object.DestroyImmediate(rectMask);
            // The mask needs a graphic for its shape; showMaskGraphic = false keeps it invisible.
            if (viewport.GetComponent<Graphic>() == null)
                viewport.AddComponent<Image>().color = Color.white;
            var mask = viewport.GetComponent<Mask>() ?? viewport.AddComponent<Mask>();
            mask.showMaskGraphic = false;
        }

        // Fixes ChatRoomPage prefabs built before UseStencilMask existed (their messages never showed).
        [InitializeOnLoadMethod]
        private static void FixChatRoomMask() => EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChatRoomPagePath);
            if (prefab == null || prefab.GetComponentInChildren<RectMask2D>(true) is not { } stale)
                return;
            var root = PrefabUtility.LoadPrefabContents(ChatRoomPagePath);
            try
            {
                var viewport = root.GetComponentInChildren<RectMask2D>(true).gameObject;
                UseStencilMask(viewport);
                PrefabUtility.SaveAsPrefabAsset(root, ChatRoomPagePath);
                Debug.Log($"ChatRoomPage: replaced the list's RectMask2D on {stale.name} with a Mask.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        };

        // ---- Entry buttons ----

        private static string AddEntryButton(string path, string sourceField, string field, string name, string text,
            bool before)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var page = FindOwner(root, field);
                if (page == null)
                    return $"no component with a '{field}' field";
                var pageObject = new SerializedObject(page);
                var property = pageObject.FindProperty(field);
                if (property == null)
                    return $"page has no '{field}' field";
                if (property.objectReferenceValue != null)
                    return "exists";
                if (pageObject.FindProperty(sourceField)?.objectReferenceValue is not Button source)
                    return $"page has no {sourceField} to copy";
                var clone = Object.Instantiate(source.gameObject, source.transform.parent);
                clone.name = name;
                clone.SetActive(true);
                clone.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + (before ? 0 : 1));
                var button = clone.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();
                var label = clone.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                    label.text = text;
                // A header button sized for an icon or a short word: widen it for the longer label.
                var element = clone.GetComponent<LayoutElement>();
                if (text.Length > 4 && element != null && element.preferredWidth > 0 && element.preferredWidth < 130f)
                    element.preferredWidth = 130f;
                property.objectReferenceValue = button;
                pageObject.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return "added";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ---- Page registry ----

        private static bool RegistryHasChatPages()
        {
            var scene = SceneManager.GetSceneByPath(BootstrapScenePath);
            if (scene.isLoaded)
                return HasChatEntries(FindManager(scene));
            // Not open: read the scene file instead of opening it.
            var text = System.IO.File.Exists(BootstrapScenePath) ? System.IO.File.ReadAllText(BootstrapScenePath) : "";
            return text.Contains("key: ChatsPage") && text.Contains("key: ChatRoomPage");
        }

        private static string RegisterPages()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "waiting: Play Mode discards scene changes; added when you leave Play Mode";
            var chats = AssetDatabase.LoadAssetAtPath<GameObject>(ChatsPagePath);
            var room = AssetDatabase.LoadAssetAtPath<GameObject>(ChatRoomPagePath);
            if (chats == null || room == null)
                return "chat page prefabs missing";
            var scene = SceneManager.GetSceneByPath(BootstrapScenePath);
            var opened = false;
            if (!scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(BootstrapScenePath, OpenSceneMode.Additive);
                opened = true;
            }
            var wasDirty = scene.isDirty;
            try
            {
                var manager = FindManager(scene);
                if (manager == null)
                    return "no UIManager in " + BootstrapScenePath;
                if (HasChatEntries(manager))
                    return "exists";
                var managerObject = new SerializedObject(manager);
                var registry = managerObject.FindProperty("pageRegistry");
                foreach (var (key, prefab) in new[] { ("ChatsPage", chats), ("ChatRoomPage", room) })
                {
                    if (Enumerable.Range(0, registry.arraySize)
                        .Any(i => registry.GetArrayElementAtIndex(i).FindPropertyRelative("key").stringValue == key))
                        continue;
                    registry.InsertArrayElementAtIndex(registry.arraySize);
                    var entry = registry.GetArrayElementAtIndex(registry.arraySize - 1);
                    entry.FindPropertyRelative("key").stringValue = key;
                    entry.FindPropertyRelative("prefab").objectReferenceValue = prefab;
                    var guid = entry.FindPropertyRelative("address.m_AssetGUID");
                    if (guid != null)
                        guid.stringValue = string.Empty;
                }
                managerObject.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(scene);
                // Save only when the scene had no other unsaved changes, so nobody's work gets saved for them.
                if (opened || !wasDirty)
                {
                    EditorSceneManager.SaveScene(scene);
                    return "added";
                }
                return "added (save the bootstrap scene to keep it)";
            }
            finally
            {
                if (opened)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static UIManager FindManager(Scene scene) =>
            scene.GetRootGameObjects().Select(go => go.GetComponentInChildren<UIManager>(true))
                .FirstOrDefault(manager => manager != null);

        private static bool HasChatEntries(UIManager manager)
        {
            if (manager == null)
                return false;
            var registry = new SerializedObject(manager).FindProperty("pageRegistry");
            var keys = Enumerable.Range(0, registry.arraySize)
                .Select(i => registry.GetArrayElementAtIndex(i))
                .Where(e => e.FindPropertyRelative("prefab").objectReferenceValue != null)
                .Select(e => e.FindPropertyRelative("key").stringValue)
                .ToHashSet();
            return keys.Contains("ChatsPage") && keys.Contains("ChatRoomPage");
        }

        // ---- Helpers ----

        private static MonoBehaviour FindPage(GameObject root) =>
            root.GetComponents<MonoBehaviour>().FirstOrDefault(c => c != null && IsPage(c.GetType()));

        private static bool IsPage(System.Type type)
        {
            for (var t = type; t != null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(UIViewPage<>))
                    return true;
            return false;
        }

        // The page or row component that declares field.
        private static MonoBehaviour FindOwner(GameObject root, string field) =>
            root.GetComponents<MonoBehaviour>()
                .FirstOrDefault(c => c != null && new SerializedObject(c).FindProperty(field) != null);

        private static T FindChild<T>(GameObject root, string name) where T : Component =>
            root.GetComponentsInChildren<T>(true).FirstOrDefault(c => c.gameObject.name == name);

        private static void SetChildText(GameObject root, string name, string text)
        {
            var label = FindChild<TMP_Text>(root, name);
            if (label != null)
                label.text = text;
        }
    }
}
