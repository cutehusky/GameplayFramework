using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Social
{
    // Prefab page (Prefabs/Pages/FriendsPage); opened with UIManager.ShowPage<FriendsPage>().
    public class FriendsPage : UIViewPage<FriendsPageViewModel>
    {
        [Header("Header")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button refreshButton;

        [Header("Add friend")]
        [SerializeField] private TMP_InputField friendIdInput;
        [SerializeField] private TMP_InputField messageInput;
        [SerializeField] private Button sendButton;

        [Header("Note editor")]
        [SerializeField] private GameObject noteEditor;
        [SerializeField] private TMP_Text noteTitleLabel;
        [SerializeField] private TMP_InputField noteInput;
        [SerializeField] private Button saveNoteButton;
        [SerializeField] private Button cancelNoteButton;

        [Header("List")]
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private FriendRow rowPrefab;

        private readonly List<ListRow> _rows = new();

        protected override void Bind()
        {
            messageInput.characterLimit = FriendApi.MaxTextLength;
            noteInput.characterLimit = FriendApi.MaxTextLength;

            friendIdInput.BindTo(ViewModel.NewFriendId, this);
            messageInput.BindTo(ViewModel.NewRequestMessage, this);
            noteInput.BindTo(ViewModel.NoteDraft, this);
            ViewModel.EditingNoteFor.Subscribe(friend =>
            {
                noteEditor.SetActive(friend != null);
                if (friend == null)
                    return;
                noteTitleLabel.text = $"Note for {FriendsPageViewModel.DisplayName(friend)}";
                noteInput.ActivateInputField();
            }).AddTo(this);
            statusLabel.BindStatus(ViewModel.Status, this);
            ViewModel.Friends.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                sendButton.interactable = !busy;
                saveNoteButton.interactable = !busy;
                foreach (var row in _rows)
                    row.SetInteractable(!busy);
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            sendButton.OnClickAsObservable().Subscribe(_ => ViewModel.SendRequestAsync().Forget()).AddTo(this);
            friendIdInput.onSubmit.AddListener(_ => ViewModel.SendRequestAsync().Forget());
            messageInput.onSubmit.AddListener(_ => ViewModel.SendRequestAsync().Forget());
            saveNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveNoteAsync().Forget()).AddTo(this);
            noteInput.onSubmit.AddListener(_ => ViewModel.SaveNoteAsync().Forget());
            cancelNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelEditNote()).AddTo(this);
        }

        private void Render(IReadOnlyList<FriendInfo> friends)
        {
            _rows.Clear();
            UIUtil.ClearExcept(listContent, emptyLabel.gameObject);
            emptyLabel.gameObject.SetActive(friends.Count == 0);

            foreach (var friend in friends)
            {
                var row = Instantiate(rowPrefab, listContent);
                var hasNote = !string.IsNullOrEmpty(friend.Note);
                var name = FriendsPageViewModel.DisplayName(friend);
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
    }
}
