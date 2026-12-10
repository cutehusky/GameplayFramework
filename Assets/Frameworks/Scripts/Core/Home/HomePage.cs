using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;

namespace Frameworks.Scripts.Core.Home
{
    // Built in code; opened with UIManager.ShowPage<HomePage>().
    public class HomePage : UIViewPage<HomePageViewModel>
    {
        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject, spacing: 20);

            var title = UIBuilder.Label(root, "Welcome", 40, FontStyles.Bold);
            var idRow = UIBuilder.Row(root, 40);
            var idLabel = UIBuilder.Label(idRow, string.Empty, 18, flexible: true, color: UIBuilder.MutedTextColor);
            var copyButton = UIBuilder.Button(idRow, "Copy ID", 140, 40, UIBuilder.SecondaryColor);
            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);

            var friendsButton = UIBuilder.Button(root, "Friends", height: 64);
            var requestsButton = UIBuilder.Button(root, "Friend requests", height: 64);
            var groupsButton = UIBuilder.Button(root, "Groups", height: 64);
            var groupInboxButton = UIBuilder.Button(root, "Group invitations", height: 64);

            // Pushes Log out to the bottom.
            var spacer = new GameObject("Spacer", typeof(RectTransform));
            spacer.transform.SetParent(root, false);
            UIBuilder.Size(spacer, flexibleHeight: 1);
            var logoutButton = UIBuilder.Button(root, "Log out", height: 56, color: UIBuilder.DangerColor);

            ViewModel.PlayerName.Subscribe(name =>
                title.text = string.IsNullOrEmpty(name) ? "Welcome" : $"Welcome, {name}").AddTo(this);
            ViewModel.PlayerId.Subscribe(id =>
            {
                idLabel.text = string.IsNullOrEmpty(id) ? "Loading your profile…" : $"Player ID: {id}";
                copyButton.interactable = !string.IsNullOrEmpty(id);
            }).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);

            copyButton.OnClickAsObservable().Subscribe(_ => ViewModel.CopyPlayerId()).AddTo(this);
            friendsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenFriends()).AddTo(this);
            requestsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenFriendRequests()).AddTo(this);
            groupsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroups()).AddTo(this);
            groupInboxButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenGroupInbox()).AddTo(this);
            logoutButton.OnClickAsObservable().Subscribe(_ =>
            {
                logoutButton.interactable = false;
                ViewModel.LogoutAsync().Forget();
            }).AddTo(this);
        }
    }
}
