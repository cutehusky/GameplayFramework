using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Home
{
    // Prefab page (Prefabs/Pages/HomePage); opened with UIManager.ShowPage<HomePage>().
    public class HomePage : UIViewPage<HomePageViewModel>
    {
        [Header("Profile")]
        [SerializeField] private ProfileView profileView;
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text playerIdLabel;
        [SerializeField] private Button copyIdButton;
        [SerializeField] private Button editProfileButton;
        [SerializeField] private TMP_Text statusLabel;

        [Header("Navigation")]
        [SerializeField] private Button friendsButton;
        [SerializeField] private Button friendRequestsButton;
        [SerializeField] private Button groupsButton;
        [SerializeField] private Button groupInvitationsButton;
        [SerializeField] private Button logoutButton;

        protected override void Bind()
        {
            ViewModel.PlayerName.Subscribe(name =>
                nameLabel.text = string.IsNullOrEmpty(name) ? "Welcome" : name).AddTo(this);
            ViewModel.PlayerName.CombineLatest(ViewModel.AvatarId, ViewModel.BackgroundId,
                    (name, avatar, background) => (name, avatar, background))
                .Subscribe(p => profileView.Show(p.name, p.avatar, p.background)).AddTo(this);
            ViewModel.PlayerId.Subscribe(id =>
            {
                playerIdLabel.text = string.IsNullOrEmpty(id) ? "Loading your profile…" : $"Player ID  {id}";
                copyIdButton.interactable = !string.IsNullOrEmpty(id);
            }).AddTo(this);
            statusLabel.BindStatus(ViewModel.Status, this);

            copyIdButton.OnClickAsObservable().Subscribe(_ => ViewModel.CopyPlayerId()).AddTo(this);
            editProfileButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenProfile()).AddTo(this);
            friendsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenFriends()).AddTo(this);
            friendRequestsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenFriendRequests()).AddTo(this);
            groupsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroups()).AddTo(this);
            groupInvitationsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroupInbox()).AddTo(this);
            logoutButton.OnClickAsObservable().Subscribe(_ =>
            {
                logoutButton.interactable = false;
                ViewModel.LogoutAsync().Forget();
            }).AddTo(this);
        }
    }
}
