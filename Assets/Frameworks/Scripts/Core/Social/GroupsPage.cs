using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Built in code; opened with UIManager.ShowPage<GroupsPage>().
    // My groups / Search tabs, a create-group form, and "Request to join" on search results.
    public class GroupsPage : UIViewPage<GroupsPageViewModel>
    {
        private readonly List<Selectable> _rowButtons = new();
        private RectTransform _list;
        private TMP_Text _emptyLabel;

        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject, spacing: 12);

            var header = UIBuilder.Row(root, 56);
            var backButton = UIBuilder.Button(header, "Back", 120, color: UIBuilder.SecondaryColor);
            UIBuilder.Label(header, "Groups", 36, FontStyles.Bold, flexible: true);
            var inboxButton = UIBuilder.Button(header, "Invitations", 170, color: UIBuilder.SecondaryColor);
            var createToggle = UIBuilder.Button(header, "New group", 160);

            // Create form.
            var createForm = UIBuilder.Row(root, 64, background: UIBuilder.RowColor, padding: 12);
            var nameInput = UIBuilder.Input(createForm, "Group name (3-32 characters)", 44);
            nameInput.characterLimit = GroupApi.NameMaxLength;
            var descriptionInput = UIBuilder.Input(createForm, "Description (optional)", 44);
            descriptionInput.characterLimit = GroupApi.DescriptionMaxLength;
            var createButton = UIBuilder.Button(createForm, "Create", 120, 44);

            var tabs = UIBuilder.Row(root, 48);
            var mineTab = UIBuilder.Button(tabs, "My groups", 180);
            var searchTab = UIBuilder.Button(tabs, "Find groups", 180);
            var refreshButton = UIBuilder.Button(tabs, "Refresh", 140, color: UIBuilder.SecondaryColor);

            // Search bar: only on the search tab.
            var searchRow = UIBuilder.Row(root, 52);
            var searchInput = UIBuilder.Input(searchRow, "Search by name…", 52);
            var searchButton = UIBuilder.Button(searchRow, "Search", 140, 52);
            var joinMessageInput = UIBuilder.Input(root, "Message with join requests (optional)", 48);
            joinMessageInput.characterLimit = GroupApi.MessageMaxLength;

            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            _list = UIBuilder.ScrollList(root);
            _emptyLabel = UIBuilder.Label(_list, string.Empty, 20, color: UIBuilder.MutedTextColor);

            BindInput(nameInput, ViewModel.NewGroupName);
            BindInput(descriptionInput, ViewModel.NewGroupDescription);
            BindInput(searchInput, ViewModel.SearchQuery);
            BindInput(joinMessageInput, ViewModel.JoinMessage);

            ViewModel.IsCreateOpen.Subscribe(open =>
            {
                createForm.gameObject.SetActive(open);
                createToggle.GetComponentInChildren<TMP_Text>().text = open ? "Close" : "New group";
            }).AddTo(this);
            ViewModel.Tab.Subscribe(tab =>
            {
                var search = tab == GroupsTab.Search;
                UIBuilder.SetTabSelected(mineTab, !search);
                UIBuilder.SetTabSelected(searchTab, search);
                searchRow.gameObject.SetActive(search);
                joinMessageInput.gameObject.SetActive(search);
                _emptyLabel.text = search
                    ? "No groups found."
                    : "You are not in a group yet. Create one or find one to join.";
            }).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);
            ViewModel.Groups.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[] { createButton, mineTab, searchTab, refreshButton, searchButton })
                    button.interactable = !busy;
                foreach (var button in _rowButtons)
                    button.interactable = !busy;
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            inboxButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenInbox()).AddTo(this);
            createToggle.OnClickAsObservable().Subscribe(_ => ViewModel.ToggleCreate()).AddTo(this);
            createButton.OnClickAsObservable().Subscribe(_ => ViewModel.CreateGroupAsync().Forget()).AddTo(this);
            mineTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupsTab.Mine)).AddTo(this);
            searchTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(GroupsTab.Search)).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            searchButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            searchInput.onSubmit.AddListener(_ => ViewModel.RefreshAsync().Forget());
        }

        private void Render(IReadOnlyList<GroupInfo> groups)
        {
            _rowButtons.Clear();
            UIBuilder.ClearExcept(_list, _emptyLabel.gameObject);
            _emptyLabel.gameObject.SetActive(groups.Count == 0);

            var mine = ViewModel.Tab.CurrentValue == GroupsTab.Mine;
            foreach (var group in groups)
            {
                var row = UIBuilder.Row(_list, 84, background: UIBuilder.RowColor, padding: 16);
                var label = UIBuilder.Label(row, string.Empty, 22, flexible: true);
                label.richText = true;
                var role = mine && !string.IsNullOrEmpty(group.MyRole) ? $" · {group.MyRole}" : string.Empty;
                label.text = $"{UIBuilder.EscapeRichText(group.Name)}" +
                             $"<size=70%><color=#A6ABB8>  {group.MemberCount}/{group.MaxMembers} members{role}</color></size>\n" +
                             $"<size=70%><color=#A6ABB8>{UIBuilder.EscapeRichText(group.Description)}</color></size>";
                UIBuilder.Size(label, height: 68, flexibleWidth: 1);

                var item = group;
                var open = UIBuilder.Button(row, "Open", 110, 44, UIBuilder.SecondaryColor);
                AddRowButton(open);
                open.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroup(item)).AddTo(row);
                if (!mine)
                {
                    var join = UIBuilder.Button(row, "Request to join", 190, 44);
                    AddRowButton(join);
                    join.OnClickAsObservable().Subscribe(_ => ViewModel.RequestToJoinAsync(item).Forget()).AddTo(row);
                }
            }
        }

        private void AddRowButton(Selectable button)
        {
            button.interactable = !ViewModel.IsBusy.CurrentValue;
            _rowButtons.Add(button);
        }

        private void BindInput(TMP_InputField field, ReactiveProperty<string> value)
        {
            field.OnValueChangedAsObservable().Subscribe(text => value.Value = text).AddTo(this);
            value.Subscribe(field.SetTextWithoutNotify).AddTo(this);
        }
    }
}
