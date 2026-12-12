using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Social;
using Frameworks.Scripts.Core.UI;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Profile
{
    // A player's profile. The signed-in player's own profile is editable: name, avatar and background.
    public class PlayerProfilePageViewModel : BackendPageViewModel
    {
        private readonly ReactiveProperty<PlayerProfileInfo> _profile = new(null);
        private readonly ReactiveProperty<bool> _isOwn = new(false);
        private readonly ReactiveProperty<IReadOnlyList<string>> _avatarOptions = new(Array.Empty<string>());
        private readonly ReactiveProperty<IReadOnlyList<string>> _backgroundOptions = new(Array.Empty<string>());
        private readonly ReactiveProperty<string> _selectedAvatar = new(null);
        private readonly ReactiveProperty<string> _selectedBackground = new(null);
        private readonly ReactiveProperty<bool> _hasChanges = new(false);
        private readonly ReactiveProperty<PlayerSettingsInfo> _settings = new(null);
        private string _playerId;
        private int _nameMinLength = 3;
        private int _nameMaxLength = 32;

        public ReadOnlyReactiveProperty<PlayerProfileInfo> Profile => _profile;
        public ReadOnlyReactiveProperty<bool> IsOwn => _isOwn;
        public ReadOnlyReactiveProperty<IReadOnlyList<string>> AvatarOptions => _avatarOptions;
        public ReadOnlyReactiveProperty<IReadOnlyList<string>> BackgroundOptions => _backgroundOptions;
        public ReadOnlyReactiveProperty<string> SelectedAvatar => _selectedAvatar;
        public ReadOnlyReactiveProperty<string> SelectedBackground => _selectedBackground;
        public ReadOnlyReactiveProperty<bool> HasChanges => _hasChanges;
        public ReadOnlyReactiveProperty<PlayerSettingsInfo> Settings => _settings;
        public ReactiveProperty<string> NameDraft { get; } = new(string.Empty);
        public int NameMaxLength => _nameMaxLength;

        public PlayerProfilePageViewModel()
        {
            Disposables.Add(_profile);
            Disposables.Add(_isOwn);
            Disposables.Add(_avatarOptions);
            Disposables.Add(_backgroundOptions);
            Disposables.Add(_selectedAvatar);
            Disposables.Add(_selectedBackground);
            Disposables.Add(_hasChanges);
            Disposables.Add(_settings);
            Disposables.Add(NameDraft);
            Disposables.Add(NameDraft.Subscribe(_ => UpdateHasChanges()));
        }

        // Called right after the page is shown (PlayerProfilePage.Show). playerId null opens the own profile.
        public void Open(string playerId)
        {
            var ownId = AuthService.Instance.PlayerSession?.PlayerId;
            _playerId = string.IsNullOrEmpty(playerId) ? ownId : playerId;
            _settings.Value = null;
            _isOwn.Value = _playerId == ownId;
            RefreshAsync().Forget();
        }

        public async UniTask RefreshAsync() => await LoadAsync(async token =>
        {
            PlayerProfileInfo profile;
            if (_isOwn.Value)
            {
                var options = await PlayerProfileApi.GetAppearanceOptionsAsync(token);
                _nameMinLength = options.NameMinLength;
                _nameMaxLength = options.NameMaxLength;
                _avatarOptions.Value = options.Avatars;
                _backgroundOptions.Value = options.Backgrounds;
                profile = await PlayerProfileApi.GetMyProfileAsync(token);
            }
            else
            {
                profile = await PlayerProfileApi.GetProfileAsync(_playerId, token);
            }
            Apply(profile);
            if (_isOwn.Value)
            {
                var settings = await PlayerProfileApi.GetMySettingsAsync(token);
                token.ThrowIfCancellationRequested();
                _settings.Value = settings;
            }
        });

        public bool HasSettingsChanges(PlayerSettingsInfo draft)
        {
            var saved = _settings.Value;
            return saved != null &&
                   (draft.CanReceiveFriendRequests != saved.CanReceiveFriendRequests ||
                    draft.CanReceiveMessagesFromNonFriends != saved.CanReceiveMessagesFromNonFriends ||
                    draft.CanJoinToIndividualGroupChatRooms != saved.CanJoinToIndividualGroupChatRooms ||
                    draft.CanReceiveGroupInvites != saved.CanReceiveGroupInvites ||
                    draft.CanOtherPlayersSeeFriends != saved.CanOtherPlayersSeeFriends);
        }

        public async UniTask SaveSettingsAsync(PlayerSettingsInfo draft)
        {
            var saved = _settings.Value;
            if (!_isOwn.Value || !HasSettingsChanges(draft))
                return;

            await RunAsync(async token =>
            {
                await PlayerProfileApi.UpdateMySettingsAsync(
                    ChangedValue(draft.CanReceiveFriendRequests, saved.CanReceiveFriendRequests),
                    ChangedValue(draft.CanReceiveMessagesFromNonFriends, saved.CanReceiveMessagesFromNonFriends),
                    ChangedValue(draft.CanJoinToIndividualGroupChatRooms, saved.CanJoinToIndividualGroupChatRooms),
                    ChangedValue(draft.CanReceiveGroupInvites, saved.CanReceiveGroupInvites),
                    ChangedValue(draft.CanOtherPlayersSeeFriends, saved.CanOtherPlayersSeeFriends), token);
                var updated = await PlayerProfileApi.GetMySettingsAsync(token);
                token.ThrowIfCancellationRequested();
                _settings.Value = updated;
            });
        }

        private static bool? ChangedValue(bool draft, bool saved) => draft == saved ? null : draft;

        public void SelectAvatar(string id)
        {
            _selectedAvatar.Value = id;
            UpdateHasChanges();
        }

        public void SelectBackground(string id)
        {
            _selectedBackground.Value = id;
            UpdateHasChanges();
        }

        public void ResetChanges()
        {
            Apply(_profile.Value);
        }

        public async UniTask SaveAsync()
        {
            var profile = _profile.Value;
            if (!_isOwn.Value || profile == null || !_hasChanges.Value)
                return;
            var name = NameDraft.Value?.Trim() ?? string.Empty;
            if (name != profile.Name && (name.Length < _nameMinLength || name.Length > _nameMaxLength))
            {
                ShowError($"Your name must be {_nameMinLength}-{_nameMaxLength} characters.");
                return;
            }

            await RunAsync(async token =>
            {
                await PlayerProfileApi.UpdateMyProfileAsync(
                    name != profile.Name ? name : null,
                    _selectedAvatar.Value != profile.AvatarId ? _selectedAvatar.Value : null,
                    _selectedBackground.Value != profile.BackgroundId ? _selectedBackground.Value : null,
                    token);
                var updated = await PlayerProfileApi.RefreshMyProfileAsync(token);
                token.ThrowIfCancellationRequested();
                Apply(updated);
            });
        }

        // Opens the direct chat with this player (BackendPageViewModel.OpenDirectChatAsync).
        public UniTask OpenChatAsync() =>
            _isOwn.Value || _profile.Value is not { } profile ? UniTask.CompletedTask : OpenDirectChatAsync(profile.Id);

        public void CopyPlayerId()
        {
            var id = _profile.Value?.Id;
            if (string.IsNullOrEmpty(id))
                return;
            GUIUtility.systemCopyBuffer = id;
        }

        private void Apply(PlayerProfileInfo profile)
        {
            if (profile == null)
                return;
            _profile.Value = profile;
            _selectedAvatar.Value = profile.AvatarId;
            _selectedBackground.Value = profile.BackgroundId;
            NameDraft.Value = profile.Name ?? string.Empty;
            UpdateHasChanges();
        }

        private void UpdateHasChanges()
        {
            var profile = _profile.Value;
            _hasChanges.Value = profile != null && _isOwn.Value &&
                                ((NameDraft.Value?.Trim() ?? string.Empty) != profile.Name ||
                                 _selectedAvatar.Value != profile.AvatarId ||
                                 _selectedBackground.Value != profile.BackgroundId);
        }
    }
}
