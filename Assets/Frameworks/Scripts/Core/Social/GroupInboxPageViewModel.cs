using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    public enum GroupInboxTab
    {
        Invitations,
        JoinRequests
    }

    // The player's pending group invitations (accept/reject) and the join requests they sent (cancel).
    public class GroupInboxPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<GroupInboxTab> _tab = new(GroupInboxTab.Invitations);
        private readonly PagedList<GroupInvitationInfo> _invitations =
            new((cursor, token) => GroupApi.ListMyInvitationsAsync(cursor, cancellationToken: token));
        private readonly PagedList<GroupJoinRequestInfo> _joinRequests =
            new((cursor, token) => GroupApi.ListMyJoinRequestsAsync(cursor, cancellationToken: token));

        public ReadOnlyReactiveProperty<GroupInboxTab> Tab => _tab;
        // Newest first, page by page.
        public PagedList<GroupInvitationInfo> Invitations => _invitations;
        public PagedList<GroupJoinRequestInfo> JoinRequests => _joinRequests;

        public GroupInboxPageViewModel()
        {
            Disposables.Add(_tab);
            Disposables.Add(_invitations);
            Disposables.Add(_joinRequests);
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public void ShowTab(GroupInboxTab tab)
        {
            if (IsBusy.CurrentValue || _tab.Value == tab)
                return;
            _tab.Value = tab;
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var tab = _tab.Value;
            await LoadAsync(token => tab == GroupInboxTab.Invitations
                ? _invitations.ReloadAsync(token)
                : _joinRequests.ReloadAsync(token));
        }

        // The list of the current tab, for the page's list view.
        public void LoadMore()
        {
            if (_tab.Value == GroupInboxTab.Invitations)
            {
                if (_invitations.CanLoadMore)
                    LoadMoreAsync(_invitations).Forget();
            }
            else if (_joinRequests.CanLoadMore)
                LoadMoreAsync(_joinRequests).Forget();
        }

        public async UniTask AcceptAsync(GroupInvitationInfo invitation)
        {
            if (!await RunAsync(token => GroupApi.AcceptInvitationAsync(invitation.Id, token)))
                return;
            _invitations.RemoveAll(item => item.Id == invitation.Id);
            GroupApi.NotifyChanged();
        }

        public async UniTask RejectAsync(GroupInvitationInfo invitation)
        {
            if (await RunAsync(token => GroupApi.RejectInvitationAsync(invitation.Id, token)))
                _invitations.RemoveAll(item => item.Id == invitation.Id);
        }

        public async UniTask CancelAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.CancelJoinRequestAsync(request.Id, token)))
                _joinRequests.RemoveAll(item => item.Id == request.Id);
        }

        public void OpenGroup(string groupId) => UIManager.Instance.ShowPage<GroupDetailPage>().Open(groupId);
    }
}
