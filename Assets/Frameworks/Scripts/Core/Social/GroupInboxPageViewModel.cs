using System;
using System.Collections.Generic;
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
    public class GroupInboxPageViewModel : SocialPageViewModel
    {
        private readonly ReactiveProperty<GroupInboxTab> _tab = new(GroupInboxTab.Invitations);
        private readonly ReactiveProperty<IReadOnlyList<GroupInvitationInfo>> _invitations =
            new(Array.Empty<GroupInvitationInfo>());
        private readonly ReactiveProperty<IReadOnlyList<GroupJoinRequestInfo>> _joinRequests =
            new(Array.Empty<GroupJoinRequestInfo>());

        public ReadOnlyReactiveProperty<GroupInboxTab> Tab => _tab;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupInvitationInfo>> Invitations => _invitations;
        public ReadOnlyReactiveProperty<IReadOnlyList<GroupJoinRequestInfo>> JoinRequests => _joinRequests;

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
            SetStatus(string.Empty);
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var tab = _tab.Value;
            await RunAsync(async token =>
            {
                if (tab == GroupInboxTab.Invitations)
                {
                    var invitations = await GroupApi.ListMyInvitationsAsync(token);
                    invitations.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
                    _invitations.Value = invitations;
                }
                else
                {
                    var requests = await GroupApi.ListMyJoinRequestsAsync(token);
                    requests.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
                    _joinRequests.Value = requests;
                }
            });
        }

        public async UniTask AcceptAsync(GroupInvitationInfo invitation)
        {
            if (!await RunAsync(token => GroupApi.AcceptInvitationAsync(invitation.Id, token),
                    $"You joined {invitation.GroupName}."))
                return;
            _invitations.Value = Without(_invitations.Value, item => item.Id == invitation.Id);
            GroupApi.NotifyChanged();
        }

        public async UniTask RejectAsync(GroupInvitationInfo invitation)
        {
            if (await RunAsync(token => GroupApi.RejectInvitationAsync(invitation.Id, token),
                    $"Declined the invitation to {invitation.GroupName}."))
                _invitations.Value = Without(_invitations.Value, item => item.Id == invitation.Id);
        }

        public async UniTask CancelAsync(GroupJoinRequestInfo request)
        {
            if (await RunAsync(token => GroupApi.CancelJoinRequestAsync(request.Id, token),
                    $"Cancelled your request to join {request.GroupName}."))
                _joinRequests.Value = Without(_joinRequests.Value, item => item.Id == request.Id);
        }

        public void OpenGroup(string groupId) => UIManager.Instance.ShowPage<GroupDetailPage>().Open(groupId);

        private static IReadOnlyList<T> Without<T>(IReadOnlyList<T> items, Predicate<T> match)
        {
            var list = new List<T>(items);
            list.RemoveAll(match);
            return list;
        }
    }
}
