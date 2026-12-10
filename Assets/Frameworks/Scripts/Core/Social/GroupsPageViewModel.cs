using System;
using System.Collections.Generic;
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
    public class GroupsPageViewModel : SocialPageViewModel
    {
        private readonly ReactiveProperty<GroupsTab> _tab = new(GroupsTab.Mine);
        private readonly ReactiveProperty<IReadOnlyList<GroupInfo>> _groups = new(Array.Empty<GroupInfo>());
        private readonly ReactiveProperty<bool> _isCreateOpen = new(false);

        public ReadOnlyReactiveProperty<GroupsTab> Tab => _tab;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupInfo>> Groups => _groups;
        public ReadOnlyReactiveProperty<bool> IsCreateOpen => _isCreateOpen;

        public ReactiveProperty<string> SearchQuery { get; } = new(string.Empty);
        // Optional message sent with "Request to join" from the search results.
        public ReactiveProperty<string> JoinMessage { get; } = new(string.Empty);
        public ReactiveProperty<string> NewGroupName { get; } = new(string.Empty);
        public ReactiveProperty<string> NewGroupDescription { get; } = new(string.Empty);

        public GroupsPageViewModel()
        {
            Disposables.Add(_tab);
            Disposables.Add(_groups);
            Disposables.Add(_isCreateOpen);
            Disposables.Add(SearchQuery);
            Disposables.Add(JoinMessage);
            Disposables.Add(NewGroupName);
            Disposables.Add(NewGroupDescription);
            // Reload after a group page (opened from here) changed something, e.g. left or deleted a group.
            Disposables.Add(GroupApi.Changed.Subscribe(_ => RefreshAsync().Forget()));
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public void ShowTab(GroupsTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab)
                return;
            _tab.Value = tab;
            _groups.Value = Array.Empty<GroupInfo>();
            SetStatus(string.Empty);
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var tab = _tab.Value;
            var query = SearchQuery.Value;
            await RunAsync(async token =>
            {
                var groups = tab == GroupsTab.Mine
                    ? await GroupApi.ListMyGroupsAsync(token)
                    : await GroupApi.SearchGroupsAsync(query, token);
                if (_tab.Value == tab)
                    _groups.Value = groups;
            });
        }

        public void ToggleCreate() => _isCreateOpen.Value = !_isCreateOpen.Value;

        public async UniTask CreateGroupAsync()
        {
            var name = NewGroupName.Value?.Trim() ?? string.Empty;
            var description = NewGroupDescription.Value?.Trim() ?? string.Empty;
            if (name.Length < GroupApi.NameMinLength || name.Length > GroupApi.NameMaxLength)
            {
                SetStatus($"The group name must be {GroupApi.NameMinLength}-{GroupApi.NameMaxLength} characters.");
                return;
            }

            string groupId = null;
            if (!await RunAsync(async token => groupId = await GroupApi.CreateGroupAsync(name, description, token),
                    $"Created {name}."))
                return;

            NewGroupName.Value = string.Empty;
            NewGroupDescription.Value = string.Empty;
            _isCreateOpen.Value = false;
            GroupApi.NotifyChanged();
            OpenGroup(groupId);
        }

        public async UniTask RequestToJoinAsync(GroupInfo group)
        {
            var message = JoinMessage.Value?.Trim();
            await RunAsync(token => GroupApi.RequestToJoinAsync(group.Id, message, token),
                $"Asked to join {group.Name}. An owner or admin will answer.");
        }

        public void OpenGroup(GroupInfo group) => OpenGroup(group.Id);

        public void OpenInbox() => UIManager.Instance.ShowPage<GroupInboxPage>();

        private static void OpenGroup(string groupId) =>
            UIManager.Instance.ShowPage<GroupDetailPage>().Open(groupId);
    }
}
