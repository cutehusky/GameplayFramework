using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using R3;

namespace Frameworks.Scripts.Core.Social
{
    // Pending friend requests: received ones can be accepted or rejected, sent ones cancelled.
    public class FriendRequestsPageViewModel : SocialPageViewModel
    {
        private readonly ReactiveProperty<FriendRequestDirection> _direction = new(FriendRequestDirection.Received);
        private readonly ReactiveProperty<IReadOnlyList<FriendRequestInfo>> _requests =
            new(Array.Empty<FriendRequestInfo>());

        public ReadOnlyReactiveProperty<FriendRequestDirection> Direction => _direction;
        public ReadOnlyReactiveProperty<IReadOnlyList<FriendRequestInfo>> Requests => _requests;

        public FriendRequestsPageViewModel()
        {
            Disposables.Add(_direction);
            Disposables.Add(_requests);
        }

        public override void OnPageShown() => RefreshAsync().Forget();

        public void ShowDirection(FriendRequestDirection direction)
        {
            if (IsBusy.CurrentValue || _direction.Value == direction)
                return;
            _direction.Value = direction;
            _requests.Value = Array.Empty<FriendRequestInfo>();
            SetStatus(string.Empty);
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync()
        {
            var direction = _direction.Value;
            await RunAsync(async token =>
            {
                var requests = await FriendApi.ListRequestsAsync(direction, cancellationToken: token);
                // Newest first.
                requests.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
                if (_direction.Value == direction)
                    _requests.Value = requests;
            });
        }

        public async UniTask AcceptAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.AcceptRequestAsync(request.Id, token),
                    $"You are now friends with {OtherName(request)}."))
                RemoveFromList(request);
        }

        public async UniTask RejectAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.RejectRequestAsync(request.Id, token),
                    $"Rejected the request from {OtherName(request)}."))
                RemoveFromList(request);
        }

        public async UniTask CancelAsync(FriendRequestInfo request)
        {
            if (await RunAsync(token => FriendApi.CancelRequestAsync(request.Id, token),
                    $"Cancelled the request to {OtherName(request)}."))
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

        private void RemoveFromList(FriendRequestInfo request)
        {
            var list = new List<FriendRequestInfo>(_requests.Value);
            list.RemoveAll(item => item.Id == request.Id);
            _requests.Value = list;
        }
    }
}
