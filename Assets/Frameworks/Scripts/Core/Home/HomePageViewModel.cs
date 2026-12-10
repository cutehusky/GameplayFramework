using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Home
{
    // The first page after sign-in: shows the player and opens the friend pages.
    public class HomePageViewModel : UIViewModel
    {
        private readonly ReactiveProperty<string> _playerName = new(string.Empty);
        private readonly ReactiveProperty<string> _playerId = new(string.Empty);
        private readonly ReactiveProperty<string> _status = new(string.Empty);
        private readonly ReactiveProperty<string> _avatarId = new(string.Empty);
        private readonly ReactiveProperty<string> _backgroundId = new(string.Empty);
        private readonly CancellationTokenSource _lifetime = new();

        public ReadOnlyReactiveProperty<string> PlayerName => _playerName;
        public ReadOnlyReactiveProperty<string> PlayerId => _playerId;
        public ReadOnlyReactiveProperty<string> Status => _status;
        public ReadOnlyReactiveProperty<string> AvatarId => _avatarId;
        public ReadOnlyReactiveProperty<string> BackgroundId => _backgroundId;

        public HomePageViewModel()
        {
            Disposables.Add(Disposable.Create(() =>
            {
                _lifetime.Cancel();
                _lifetime.Dispose();
            }));
            Disposables.Add(_playerName);
            Disposables.Add(_playerId);
            Disposables.Add(_status);
            Disposables.Add(_avatarId);
            Disposables.Add(_backgroundId);
            // Home stays open under the profile page, so it follows edits made there.
            PlayerProfileApi.ProfileUpdated += OnProfileUpdated;
            Disposables.Add(Disposable.Create(() => PlayerProfileApi.ProfileUpdated -= OnProfileUpdated));
        }

        public override void OnPageShown()
        {
            LoadProfileAsync().Forget();
        }

        private async UniTaskVoid LoadProfileAsync()
        {
            try
            {
                var session = await AuthService.Instance.GetPlayerSessionAsync(cancellationToken: _lifetime.Token);
                _playerName.Value = session?.Name ?? string.Empty;
                _playerId.Value = session?.PlayerId ?? string.Empty;
                _avatarId.Value = session?.AvatarId ?? string.Empty;
                _backgroundId.Value = session?.BackgroundId ?? string.Empty;
                _status.Value = string.Empty;
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _status.Value = "Could not load your profile. " + FriendApi.DescribeError(exception);
            }
        }

        public void CopyPlayerId()
        {
            if (string.IsNullOrEmpty(_playerId.Value))
                return;
            GUIUtility.systemCopyBuffer = _playerId.Value;
            _status.Value = "Player ID copied. Share it so others can add you.";
        }

        private void OnProfileUpdated(PlayerProfileInfo profile)
        {
            if (profile == null || profile.Id != _playerId.Value)
                return;
            _playerName.Value = profile.Name ?? string.Empty;
            _avatarId.Value = profile.AvatarId ?? string.Empty;
            _backgroundId.Value = profile.BackgroundId ?? string.Empty;
        }

        public void OpenProfile() => PlayerProfilePage.Show();

        public void OpenFriends() => UIManager.Instance.ShowPage<FriendsPage>();

        public void OpenFriendRequests() => UIManager.Instance.ShowPage<FriendRequestsPage>();

        public void OpenGroups() => UIManager.Instance.ShowPage<GroupsPage>();

        public void OpenGroupInbox() => UIManager.Instance.ShowPage<GroupInboxPage>();

        public async UniTask LogoutAsync()
        {
            AuthService.Instance.Logout();
            // Home is the root page after sign-in, so the Login page replaces it.
            await UIManager.Instance.ShowPage("LoginPage", true);
        }
    }
}
