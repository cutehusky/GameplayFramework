using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/GroupsPage); opened with UIManager.ShowPage<GroupsPage>().
    // My groups / Search tabs, a create-group form, and "Request to join" on search results.
    public class GroupsPage : BackendPage<GroupsPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button inboxButton;
        [SerializeField] private Button createToggleButton;

        [Header("Create form")]
        [SerializeField] private ModalDialog createDialog;
        [SerializeField] private TMP_InputField nameInput;
        [SerializeField] private TMP_InputField descriptionInput;
        [FormerlySerializedAs("visibilityPicker")] [SerializeField] private ChoicePicker visibilityPicker;
        [SerializeField] private Button createButton;

        [Header("Tabs and search")]
        [SerializeField] private Button mineTab;
        [SerializeField] private Button searchTab;
        [SerializeField] private Button refreshButton;
        [SerializeField] private GameObject searchBar;
        [SerializeField] private TMP_InputField searchInput;
        [SerializeField] private Button searchButton;

        [Header("List")]
        [SerializeField] private PagedListView list;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private GroupRow rowPrefab;

        [Header("Request to join")]
        [SerializeField] private ModalDialog joinDialog;
        [SerializeField] private TMP_InputField joinMessageInput;
        [SerializeField] private Button sendJoinButton;

        protected override void BindPage()
        {
            nameInput.characterLimit = GroupApi.NameMaxLength;
            descriptionInput.characterLimit = GroupApi.DescriptionMaxLength;
            joinMessageInput.characterLimit = GroupApi.MessageMaxLength;

            nameInput.BindTo(ViewModel.NewGroupName, this);
            descriptionInput.BindTo(ViewModel.NewGroupDescription, this);
            visibilityPicker.Bind(ViewModel.NewGroupPrivate, this);
            searchInput.BindTo(ViewModel.SearchQuery, this);
            joinMessageInput.BindTo(ViewModel.JoinMessage, this);

            ViewModel.IsCreateOpen.Subscribe(open =>
            {
                createDialog.SetOpen(open);
                if (open)
                    nameInput.ActivateInputField();
            }).AddTo(this);
            ViewModel.Tab.Subscribe(tab =>
            {
                var search = tab == GroupsTab.Search;
                UIUtil.SetTabSelected(mineTab, !search);
                UIUtil.SetTabSelected(searchTab, search);
                searchBar.SetActive(search);
                emptyLabel.text = search
                    ? "No groups found."
                    : "You are not in a group yet. Create one or find one to join.";
            }).AddTo(this);
            ViewModel.Groups.Items.Subscribe(_ => Render()).AddTo(this);
            ViewModel.Groups.IsLoadingMore.Subscribe(list.SetLoadingMore).AddTo(this);
            list.NearEnd.Subscribe(_ => ViewModel.LoadMore()).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[] { createButton, mineTab, searchTab, refreshButton, searchButton })
                    button.interactable = !busy;
                list.RefreshVisible();
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            inboxButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenInbox()).AddTo(this);
            createDialog.Bind(ViewModel.CloseCreate, this);
            joinDialog.Bind(ViewModel.CloseJoin, this);
            ViewModel.JoiningGroup.Subscribe(group =>
            {
                joinDialog.SetOpen(group != null);
                if (group == null)
                    return;
                joinDialog.SetTitle($"Request to join {UIUtil.EscapeRichText(group.Name)}");
                joinMessageInput.ActivateInputField();
            }).AddTo(this);
            sendJoinButton.OnClickAsObservable().Subscribe(_ => ViewModel.RequestToJoinAsync().Forget()).AddTo(this);
            joinMessageInput.onSubmit.AddListener(_ => ViewModel.RequestToJoinAsync().Forget());
            createToggleButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenCreate()).AddTo(this);
            createButton.OnClickAsObservable().Subscribe(_ => ViewModel.CreateGroupAsync().Forget()).AddTo(this);
            mineTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupsTab.Mine)).AddTo(this);
            searchTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupsTab.Search)).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            searchButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            searchInput.onSubmit.AddListener(_ => ViewModel.RefreshAsync().Forget());
        }

        private void Render()
        {
            SetEmpty(emptyLabel, ViewModel.Groups.Items.CurrentValue.Count == 0);
            list.Present(rowPrefab, ViewModel.Groups, (row, group) =>
            {
                row.BeginBind();
                var mine = ViewModel.Tab.CurrentValue == GroupsTab.Mine;
                var member = !string.IsNullOrEmpty(group.MyRole);
                var role = member ? $" · {group.MyRole}" : string.Empty;
                row.SetContent(group.Name,
                    $"{UIUtil.EscapeRichText(group.Name)}  <size=75%><color=#9AA3B5>{group.MemberCount}/{group.MaxMembers} members{role}</color></size>",
                    UIUtil.EscapeRichText(group.Description));
                row.JoinButton.gameObject.SetActive(!mine && !member);
                if (row.ChatButton != null)
                    row.ChatButton.gameObject.SetActive(member);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);

                row.RowButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(group)).AddTo(row.Bindings);
                row.JoinButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenJoin(group)).AddTo(row.Bindings);
                if (row.ChatButton != null)
                    row.ChatButton.OnClickAsObservable()
                        .Subscribe(_ => ViewModel.OpenGroupChatAsync(group.Id).Forget()).AddTo(row.Bindings);
            });
        }
    }
}
