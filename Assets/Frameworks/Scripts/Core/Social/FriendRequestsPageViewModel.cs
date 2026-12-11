using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    // Pending friend requests, newest or oldest first, page by page: received ones can be accepted or rejected, sent ones
    // cancelled.
    public class FriendRequestsPageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<FriendRequestDirection> _direction = new(FriendRequestDirection.Received);
        private readonly PagedList<FriendRequestInfo> _requests = new();
        private readonly SortChoice _sort = new((FriendSorts.Newest, "Newest"), (FriendSorts.Oldest, "Oldest"));

        public ReadOnlyReactiveProperty<FriendRequestDirection> Direction => _direction;
        public PagedList<FriendRequestInfo> Requests => _requests;

        public FriendRequestsPageViewModel()
        {
            Disposables.Add(_direction);
            Disposables.Add(_requests);
            Disposables.Add(_sort);
            ShowSort();
        }

        protected override SortChoice CurrentSort => _sort;

        protected override UniTask ReloadForSortAsync() => RefreshAsync();

        public override void OnPageShown() => RefreshAsync().Forget();

        public void ShowDirection(FriendRequestDirection direction)
        {
            if (IsBusy.CurrentValue || _direction.Value == direction)
                return;
            _direction.Value = direction;
            _requests.Clear();
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var direction = _direction.Value;
            var sort = _sort.Value;
            await LoadAsync(token => _requests.ReloadAsync(token, (cursor, pageToken) =>
                FriendApi.ListRequestsAsync(direction, cursor: cursor, sort: sort, cancellationToken: pageToken)));
        }

        public void LoadMore()
        {
            if (_requests.CanLoadMore)
                LoadMoreAsync(_requests).Forget();
        }

        public async UniTask AcceptAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.AcceptRequestAsync(request.Id, token)))
                RemoveFromList(request);
        }

        public async UniTask RejectAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.RejectRequestAsync(request.Id, token)))
                RemoveFromList(request);
        }

        public async UniTask CancelAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.CancelRequestAsync(request.Id, token)))
                RemoveFromList(request);
        }

        // The player on the other side of the request, for the current direction.
        public string OtherName(FriendRequestInfo request)
        {
            var received = _direction.Value == FriendRequestDirection.Received;
            var name = received ? request.RequesterName : request.ReceiverName;
            var id = received ? request.RequesterId : request.ReceiverId;
            return string.IsNullOrEmpty(name) ? id : name;
        }

        public string OtherId(FriendRequestInfo request) =>
            _direction.Value == FriendRequestDirection.Received ? request.RequesterId : request.ReceiverId;

        private void RemoveFromList(FriendRequestInfo request) => _requests.RemoveAll(item => item.Id == request.Id);
    }
}
