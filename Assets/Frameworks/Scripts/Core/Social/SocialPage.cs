using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Profile;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/SocialPage); opened with UIManager.ShowPage<SocialPage>().
    // Tabs: Friends and Find players. The header opens friend requests and the blocked list.
    public class SocialPage : BackendPage<SocialPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button requestsButton;
        [SerializeField] private Button blockedButton;

        [Header("Tabs")]
        [SerializeField] private Button friendsTab;
        [SerializeField] private Button findTab;
        [SerializeField] private Button refreshButton;

        [Header("Find players")]
        [SerializeField] private GameObject searchBar;
        [SerializeField] private TMP_InputField searchInput;
        [SerializeField] private Button searchButton;

        [Header("List")]
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private FriendRow friendRowPrefab;
        [SerializeField] private PlayerSearchRow playerRowPrefab;

        [Header("Add friend dialog")]
        [SerializeField] private ModalDialog addFriendDialog;
        [SerializeField] private TMP_InputField messageInput;
        [SerializeField] private Button sendButton;

        [Header("Note dialog")]
        [SerializeField] private ModalDialog noteDialog;
        [SerializeField] private TMP_Text noteTitleLabel;
        [SerializeField] private TMP_InputField noteInput;
        [SerializeField] private Button saveNoteButton;
        [SerializeField] private Button cancelNoteButton;

        private readonly List<ListRow> _rows = new();
        private bool _bound;

        protected override void BindPage()
        {
            messageInput.characterLimit = FriendApi.MaxTextLength;
            noteInput.characterLimit = FriendApi.MaxTextLength;
            searchInput.characterLimit = 64;

            searchInput.BindTo(ViewModel.SearchQuery, this);
            messageInput.BindTo(ViewModel.RequestMessage, this);
            noteInput.BindTo(ViewModel.NoteDraft, this);

            ViewModel.Tab.Subscribe(tab =>
            {
                UIUtil.SetTabSelected(friendsTab, tab == SocialTab.Friends);
                UIUtil.SetTabSelected(findTab, tab == SocialTab.FindPlayers);
                searchBar.SetActive(tab == SocialTab.FindPlayers);
                if (tab == SocialTab.FindPlayers)
                    searchInput.ActivateInputField();
                Render();
            }).AddTo(this);
            ViewModel.Friends.Subscribe(_ => RenderIf(SocialTab.Friends)).AddTo(this);
            ViewModel.SearchResults.Subscribe(_ => RenderIf(SocialTab.FindPlayers)).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                foreach (var button in new Selectable[]
                         {
                             refreshButton, searchButton, sendButton, saveNoteButton, friendsTab, findTab
                         })
                    button.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            noteDialog.Bind(ViewModel.CancelEditNote, this);
            ViewModel.EditingNoteFor.Subscribe(friend =>
            {
                noteDialog.SetOpen(friend != null);
                if (friend == null)
                    return;
                noteTitleLabel.text = $"Note for {UIUtil.EscapeRichText(SocialPageViewModel.DisplayName(friend))}";
                noteInput.ActivateInputField();
            }).AddTo(this);
            addFriendDialog.Bind(ViewModel.CloseAdd, this);
            ViewModel.AddingPlayer.Subscribe(player =>
            {
                addFriendDialog.SetOpen(player != null);
                if (player == null)
                    return;
                addFriendDialog.SetTitle($"Add {UIUtil.EscapeRichText(player.Name)} as a friend");
                messageInput.ActivateInputField();
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            requestsButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenRequests()).AddTo(this);
            blockedButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenBlocked()).AddTo(this);
            friendsTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(SocialTab.Friends)).AddTo(this);
            findTab.OnClickAsObservable().Subscribe(_ => ViewModel.ShowTab(SocialTab.FindPlayers)).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            searchButton.OnClickAsObservable().Subscribe(_ => ViewModel.SearchAsync().Forget()).AddTo(this);
            searchInput.onSubmit.AddListener(_ => ViewModel.SearchAsync().Forget());
            sendButton.OnClickAsObservable().Subscribe(_ => ViewModel.SendRequestAsync().Forget()).AddTo(this);
            messageInput.onSubmit.AddListener(_ => ViewModel.SendRequestAsync().Forget());
            saveNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveNoteAsync().Forget()).AddTo(this);
            noteInput.onSubmit.AddListener(_ => ViewModel.SaveNoteAsync().Forget());
            cancelNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelEditNote()).AddTo(this);
            _bound = true;
            Render();
        }

        private void RenderIf(SocialTab tab)
        {
            if (ViewModel.Tab.CurrentValue == tab)
                Render();
        }

        private void Render()
        {
            // The subscriptions above fire while Bind is still wiring; render once everything is bound.
            if (!_bound)
                return;
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            if (ViewModel.Tab.CurrentValue == SocialTab.Friends)
                RenderFriends(ViewModel.Friends.CurrentValue);
            else
                RenderSearch(ViewModel.SearchResults.CurrentValue);
        }

        private void RenderFriends(IReadOnlyList<FriendInfo> friends)
        {
            emptyLabel.text = "No friends yet. Find players to add some.";
            SetEmpty(emptyLabel, friends.Count == 0);
            foreach (var friend in friends)
            {
                var row = Instantiate(friendRowPrefab, listContent);
                var hasNote = !string.IsNullOrEmpty(friend.Note);
                var name = SocialPageViewModel.DisplayName(friend);
                row.SetContent(name, UIUtil.EscapeRichText(name),
                    friend.PlayerId + (hasNote ? $"\n<i>Note: {UIUtil.EscapeRichText(friend.Note)}</i>" : string.Empty));
                row.NoteButton.SetText(hasNote ? "Edit note" : "Add note");
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
                _rows.Add(row);

                var item = friend;
                row.OnAvatarClick(() => ViewModel.OpenProfile(item.PlayerId));
                row.NoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.BeginEditNote(item)).AddTo(row);
                row.RemoveButton.OnClickAsObservable().Subscribe(_ => ViewModel.RemoveAsync(item).Forget()).AddTo(row);
                row.BlockButton.OnClickAsObservable().Subscribe(_ => ViewModel.BlockAsync(item).Forget()).AddTo(row);
            }
        }

        private void RenderSearch(IReadOnlyList<PlayerSearchResult> players)
        {
            emptyLabel.text = ViewModel.HasSearched.CurrentValue
                ? "No players found."
                : "Search by name, or paste a player ID.";
            SetEmpty(emptyLabel, players.Count == 0);
            foreach (var player in players)
            {
                var row = Instantiate(playerRowPrefab, listContent);
                var requested = ViewModel.IsRequested(player);
                var tag = player.IsFriend ? "Friend" : requested ? "Request sent" : null;
                var tagText = tag == null ? string.Empty : $"  <size=75%><b><color=#FFBD74>{tag}</color></b></size>";
                row.SetContent(player.Name, UIUtil.EscapeRichText(player.Name) + tagText, player.Id);
                row.AddFriendButton.gameObject.SetActive(tag == null);
                row.SetInteractable(!ViewModel.IsBusy.CurrentValue);
                _rows.Add(row);

                var item = player;
                row.RowButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenProfile(item.Id)).AddTo(row);
                row.OnAvatarClick(() => ViewModel.OpenProfile(item.Id));
                row.AddFriendButton.OnClickAsObservable().Subscribe(_ => ViewModel.OpenAdd(item)).AddTo(row);
            }
        }
    }
}
