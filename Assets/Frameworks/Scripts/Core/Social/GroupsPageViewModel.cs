using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    public enum GroupsTab
    {
        Mine,
        Search
    }

    // The player's groups, searching groups to join, and creating a group.
    public class GroupsPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<GroupsTab> _tab = new(GroupsTab.Mine);
        private readonly PagedList<GroupInfo> _groups = new();
        private readonly SortChoice _mineSort =
            new((GroupSorts.Joined, "Joined"), (GroupSorts.Recent, "Recently joined"), (GroupSorts.Name, "Name"));
        private readonly SortChoice _searchSort = new((GroupSorts.Name, "Name"), (GroupSorts.Newest, "Newest"));
        private readonly ReactiveProperty<bool> _isCreateOpen = new(false);
        private readonly ReactiveProperty<GroupInfo> _joining = new(null);

        public ReadOnlyReactiveProperty<GroupsTab> Tab => _tab;
        // My groups or search results, in the tab's sort order, page by page.
        public PagedList<GroupInfo> Groups => _groups;
        public ReadOnlyReactiveProperty<bool> IsCreateOpen => _isCreateOpen;
        // The group in the "Request to join" dialog, or null when it is closed.
        public ReadOnlyReactiveProperty<GroupInfo> JoiningGroup => _joining;

        public ReactiveProperty<string> SearchQuery { get; } = new(string.Empty);
        // Optional message sent with "Request to join" from the search results.
        public ReactiveProperty<string> JoinMessage { get; } = new(string.Empty);
        public ReactiveProperty<string> NewGroupName { get; } = new(string.Empty);
        public ReactiveProperty<string> NewGroupDescription { get; } = new(string.Empty);
        public ReactiveProperty<bool> NewGroupPrivate { get; } = new(false);

        public GroupsPageViewModel()
        {
            Disposables.Add(_tab);
            Disposables.Add(_groups);
            Disposables.Add(_isCreateOpen);
            Disposables.Add(_joining);
            Disposables.Add(SearchQuery);
            Disposables.Add(JoinMessage);
            Disposables.Add(NewGroupName);
            Disposables.Add(NewGroupDescription);
            Disposables.Add(NewGroupPrivate);
            Disposables.Add(_mineSort);
            Disposables.Add(_searchSort);
            ShowSort();
            // Reload after a group page (opened from here) changed something, e.g. left or deleted a group.
            Disposables.Add(GroupApi.Changed.Subscribe(_ => RefreshAsync().Forget()));
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public void ShowTab(GroupsTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab)
                return;
            _tab.Value = tab;
            ShowSort();
            _groups.Clear();
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var tab = _tab.Value;
            var query = SearchQuery.Value;
            var sort = CurrentSort.Value;
            await LoadAsync(token => _groups.ReloadAsync(token, tab == GroupsTab.Mine
                ? (cursor, pageToken) => GroupApi.ListMyGroupsAsync(cursor, sort: sort, cancellationToken: pageToken)
                : (cursor, pageToken) =>
                    GroupApi.SearchGroupsAsync(query, cursor, sort: sort, cancellationToken: pageToken)));
        }

        protected override SortChoice CurrentSort => _tab.Value == GroupsTab.Mine ? _mineSort : _searchSort;

        protected override UniTask ReloadForSortAsync() => RefreshAsync();

        public void LoadMore()
        {
            if (_groups.CanLoadMore)
                LoadMoreAsync(_groups).Forget();
        }

        // The "New group" dialog.
        public void OpenCreate() => _isCreateOpen.Value = true;

        public void CloseCreate() => _isCreateOpen.Value = false;

        public async UniTask CreateGroupAsync()
        {
            var name = NewGroupName.Value?.Trim() ?? string.Empty;
            var description = NewGroupDescription.Value?.Trim() ?? string.Empty;
            if (name.Length < GroupApi.NameMinLength || name.Length > GroupApi.NameMaxLength)
            {
                ShowError($"The group name must be {GroupApi.NameMinLength}-{GroupApi.NameMaxLength} characters.");
                return;
            }

            var visibility = NewGroupPrivate.Value ? GroupVisibility.Private : GroupVisibility.Public;
            string groupId = null;
            if (!await RunAsync(async token =>
                    groupId = await GroupApi.CreateGroupAsync(name, description, visibility, token)))
                return;

            NewGroupName.Value = string.Empty;
            NewGroupDescription.Value = string.Empty;
            NewGroupPrivate.Value = false;
            _isCreateOpen.Value = false;
            GroupApi.NotifyChanged();
            OpenGroup(groupId);
        }

        public void OpenJoin(GroupInfo group)
        {
            JoinMessage.Value = string.Empty;
            _joining.Value = group;
        }

        public void CloseJoin() => _joining.Value = null;

        public async UniTask RequestToJoinAsync()
        {
            if (_joining.Value is not { } group)
                return;
            var message = JoinMessage.Value?.Trim();
            if (await RunAsync(token => GroupApi.RequestToJoinAsync(group.Id, message, token)))
            {
                JoinMessage.Value = string.Empty;
                _joining.Value = null;
            }
        }

        public void OpenGroup(GroupInfo group) => OpenGroup(group.Id);

        public void OpenInbox() => UIManager.Instance.ShowPage<GroupInboxPage>();

        private static void OpenGroup(string groupId) =>
            UIManager.Instance.ShowPage<GroupDetailPage>().Open(groupId);
    }
}
