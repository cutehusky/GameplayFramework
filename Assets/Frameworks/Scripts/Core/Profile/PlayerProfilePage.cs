using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Profile
{
    // Prefab page (Prefabs/Pages/PlayerProfilePage); opened with PlayerProfilePage.Show(playerId).
    // Shows a player's avatar, background and name; the own profile also gets the editor.
    public class PlayerProfilePage : BackendPage<PlayerProfilePageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private Button refreshButton;
        [Tooltip("Optional: opens a direct chat with the player; hidden on the own profile.")]
        [SerializeField] private Button messageButton;

        [Header("Profile card")]
        [SerializeField] private ProfileView profileView;
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text playerIdLabel;
        [SerializeField] private Button copyIdButton;

        [Header("Editor (own profile)")]
        [SerializeField] private GameObject editor;
        [SerializeField] private TMP_InputField nameInput;
        [SerializeField] private RectTransform avatarOptionsContent;
        [SerializeField] private RectTransform backgroundOptionsContent;
        [SerializeField] private AppearanceOption avatarOptionPrefab;
        [SerializeField] private AppearanceOption backgroundOptionPrefab;
        [SerializeField] private Button saveButton;
        [SerializeField] private Button resetButton;

        [Header("Privacy (own profile)")]
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private Toggle receiveFriendRequests;
        [SerializeField] private Toggle receiveMessagesFromNonFriends;
        [SerializeField] private Toggle joinIndividualGroupChatRooms;
        [SerializeField] private Toggle receiveGroupInvites;
        [SerializeField] private Toggle showFriends;
        [SerializeField] private Button saveSettingsButton;

        private readonly List<AppearanceOption> _avatarOptions = new();
        private readonly List<AppearanceOption> _backgroundOptions = new();

        // playerId null (or the signed-in player's id) opens the own, editable profile.
        public static PlayerProfilePage Show(string playerId = null)
        {
            var page = UIManager.Instance.ShowPage<PlayerProfilePage>();
            page.Open(playerId);
            return page;
        }

        public void Open(string playerId) => ViewModel.Open(playerId);

        protected override void BindPage()
        {
            nameInput.BindTo(ViewModel.NameDraft, this);

            ViewModel.IsOwn.Subscribe(own =>
            {
                editor.SetActive(own);
                if (messageButton != null)
                    messageButton.gameObject.SetActive(!own);
                titleLabel.text = own ? "Your profile" : "Player profile";
                nameInput.characterLimit = ViewModel.NameMaxLength;
            }).AddTo(this);
            ViewModel.Profile.Subscribe(profile =>
            {
                playerIdLabel.text = profile == null ? "Loading…" : $"Player ID  {profile.Id}";
                copyIdButton.interactable = profile != null;
                UpdatePreview();
            }).AddTo(this);
            // The card previews unsaved changes on the own profile.
            ViewModel.NameDraft.Subscribe(_ => UpdatePreview()).AddTo(this);
            ViewModel.SelectedAvatar.Subscribe(id =>
            {
                foreach (var option in _avatarOptions)
                    option.SetSelected(option.Id == id);
                UpdatePreview();
            }).AddTo(this);
            ViewModel.SelectedBackground.Subscribe(id =>
            {
                foreach (var option in _backgroundOptions)
                    option.SetSelected(option.Id == id);
                UpdatePreview();
            }).AddTo(this);
            ViewModel.AvatarOptions.Subscribe(ids => BuildOptions(ids, avatarOptionsContent, avatarOptionPrefab,
                _avatarOptions, true)).AddTo(this);
            ViewModel.BackgroundOptions.Subscribe(ids => BuildOptions(ids, backgroundOptionsContent,
                backgroundOptionPrefab, _backgroundOptions, false)).AddTo(this);
            ViewModel.IsBusy.CombineLatest(ViewModel.HasChanges, (busy, changed) => (busy, changed))
                .Subscribe(state =>
                {
                    refreshButton.interactable = !state.busy;
                    if (messageButton != null)
                        messageButton.interactable = !state.busy;
                    saveButton.interactable = !state.busy && state.changed;
                    resetButton.interactable = !state.busy && state.changed;
                    foreach (var option in _avatarOptions)
                        option.Button.interactable = !state.busy;
                    foreach (var option in _backgroundOptions)
                        option.Button.interactable = !state.busy;
                }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            if (messageButton != null)
                messageButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenChatAsync().Forget()).AddTo(this);
            copyIdButton.OnClickAsObservable().Subscribe(_ => ViewModel.CopyPlayerId()).AddTo(this);
            saveButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveAsync().Forget()).AddTo(this);
            resetButton.OnClickAsObservable().Subscribe(_ => ViewModel.ResetChanges()).AddTo(this);
            nameInput.onSubmit.AddListener(_ => ViewModel.SaveAsync().Forget());

            if (settingsPanel != null)
                BindSettings();
        }

        private void BindSettings()
        {
            var toggles = new[]
            {
                receiveFriendRequests, receiveMessagesFromNonFriends, joinIndividualGroupChatRooms,
                receiveGroupInvites, showFriends
            };
            foreach (var toggle in toggles)
                toggle.OnValueChangedAsObservable().Subscribe(_ => UpdateSaveSettingsButton()).AddTo(this);

            ViewModel.Settings.Subscribe(settings =>
            {
                settingsPanel.SetActive(settings != null);
                if (settings != null)
                {
                    receiveFriendRequests.SetIsOnWithoutNotify(settings.CanReceiveFriendRequests);
                    receiveMessagesFromNonFriends.SetIsOnWithoutNotify(settings.CanReceiveMessagesFromNonFriends);
                    joinIndividualGroupChatRooms.SetIsOnWithoutNotify(settings.CanJoinToIndividualGroupChatRooms);
                    receiveGroupInvites.SetIsOnWithoutNotify(settings.CanReceiveGroupInvites);
                    showFriends.SetIsOnWithoutNotify(settings.CanOtherPlayersSeeFriends);
                }
                UpdateSaveSettingsButton();
            }).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var toggle in toggles)
                    toggle.interactable = !busy;
                UpdateSaveSettingsButton();
            }).AddTo(this);
            saveSettingsButton.OnClickAsObservable()
                .Subscribe(_ => ViewModel.SaveSettingsAsync(ReadSettingsDraft()).Forget()).AddTo(this);
        }

        private void UpdateSaveSettingsButton() => saveSettingsButton.interactable =
            !ViewModel.IsBusy.CurrentValue && ViewModel.HasSettingsChanges(ReadSettingsDraft());

        private PlayerSettingsInfo ReadSettingsDraft() => new()
        {
            CanReceiveFriendRequests = receiveFriendRequests.isOn,
            CanReceiveMessagesFromNonFriends = receiveMessagesFromNonFriends.isOn,
            CanJoinToIndividualGroupChatRooms = joinIndividualGroupChatRooms.isOn,
            CanReceiveGroupInvites = receiveGroupInvites.isOn,
            CanOtherPlayersSeeFriends = showFriends.isOn
        };

        private void UpdatePreview()
        {
            var profile = ViewModel.Profile.CurrentValue;
            var own = ViewModel.IsOwn.CurrentValue;
            var name = own ? ViewModel.NameDraft.Value?.Trim() : profile?.Name;
            if (string.IsNullOrEmpty(name))
                name = profile?.Name ?? string.Empty;
            nameLabel.text = profile == null ? "Loading…" : name;
            profileView.Show(name,
                own ? ViewModel.SelectedAvatar.CurrentValue : profile?.AvatarId,
                own ? ViewModel.SelectedBackground.CurrentValue : profile?.BackgroundId);
        }

        private void BuildOptions(IReadOnlyList<string> ids, RectTransform content, AppearanceOption prefab,
            List<AppearanceOption> options, bool avatars)
        {
            foreach (var option in options)
                Destroy(option.gameObject);
            options.Clear();
            var catalog = profileView.Catalog;
            var selected = avatars ? ViewModel.SelectedAvatar.CurrentValue : ViewModel.SelectedBackground.CurrentValue;
            foreach (var id in ids)
            {
                var option = Instantiate(prefab, content);
                option.name = id;
                option.Set(avatars ? catalog.Avatar(id) : catalog.Background(id), id);
                option.SetSelected(id == selected);
                option.Button.interactable = !ViewModel.IsBusy.CurrentValue;
                var item = id;
                option.Button.OnClickAsObservable().Subscribe(_ =>
                {
                    if (avatars)
                        ViewModel.SelectAvatar(item);
                    else
                        ViewModel.SelectBackground(item);
                }).AddTo(option);
                options.Add(option);
            }
        }
    }
}
