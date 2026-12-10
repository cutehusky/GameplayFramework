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
    // Built in code; opened with UIManager.ShowPage<FriendsPage>().
    public class FriendsPage : UIViewPage<FriendsPageViewModel>
    {
        private readonly List<Selectable> _rowButtons = new();
        private RectTransform _list;
        private TMP_Text _emptyLabel;

        protected override void Bind()
        {
            var root = UIBuilder.SetUpPage(gameObject, spacing: 12);

            var header = UIBuilder.Row(root, 56);
            var backButton = UIBuilder.Button(header, "Back", 120, color: UIBuilder.SecondaryColor);
            UIBuilder.Label(header, "Friends", 36, FontStyles.Bold, flexible: true);
            var refreshButton = UIBuilder.Button(header, "Refresh", 140, color: UIBuilder.SecondaryColor);

            var addRow = UIBuilder.Row(root, 52);
            var idInput = UIBuilder.Input(addRow, "Player ID to add…", 52);
            var sendButton = UIBuilder.Button(addRow, "Send request", 200, 52);
            var messageInput = UIBuilder.Input(root, "Message (optional)", 52);
            messageInput.characterLimit = FriendApi.MaxTextLength;

            // Note editor: shown while editing one friend's private note.
            var noteEditor = UIBuilder.Row(root, 64, background: UIBuilder.RowColor, padding: 12);
            var noteTitle = UIBuilder.Label(noteEditor, string.Empty, 18, color: UIBuilder.MutedTextColor);
            UIBuilder.Size(noteTitle, 220, 40);
            var noteInput = UIBuilder.Input(noteEditor, "Only you can see this note", 44);
            noteInput.characterLimit = FriendApi.MaxTextLength;
            var saveNoteButton = UIBuilder.Button(noteEditor, "Save", 100, 44);
            var cancelNoteButton = UIBuilder.Button(noteEditor, "Cancel", 110, 44, UIBuilder.SecondaryColor);

            var status = UIBuilder.Label(root, string.Empty, 18, color: UIBuilder.MutedTextColor);
            _list = UIBuilder.ScrollList(root);
            _emptyLabel = UIBuilder.Label(_list, "No friends yet. Send a request with their player ID.", 20,
                color: UIBuilder.MutedTextColor);

            BindInput(idInput, ViewModel.NewFriendId);
            BindInput(messageInput, ViewModel.NewRequestMessage);
            BindInput(noteInput, ViewModel.NoteDraft);
            ViewModel.EditingNoteFor.Subscribe(friend =>
            {
                noteEditor.gameObject.SetActive(friend != null);
                if (friend == null)
                    return;
                noteTitle.text = $"Note for {FriendsPageViewModel.DisplayName(friend)}";
                noteInput.ActivateInputField();
            }).AddTo(this);
            ViewModel.Status.Subscribe(text =>
            {
                status.text = text;
                status.gameObject.SetActive(!string.IsNullOrEmpty(text));
            }).AddTo(this);
            ViewModel.Friends.Subscribe(Render).AddTo(this);
            ViewModel.IsBusy.Subscribe(busy =>
            {
                refreshButton.interactable = !busy;
                sendButton.interactable = !busy;
                saveNoteButton.interactable = !busy;
                foreach (var button in _rowButtons)
                    button.interactable = !busy;
            }).AddTo(this);

            backButton.OnClickAsObservable().Subscribe(_ => ViewModel.Back()).AddTo(this);
            refreshButton.OnClickAsObservable().Subscribe(_ => ViewModel.RefreshAsync().Forget()).AddTo(this);
            sendButton.OnClickAsObservable().Subscribe(_ => ViewModel.SendRequestAsync().Forget()).AddTo(this);
            idInput.onSubmit.AddListener(_ => ViewModel.SendRequestAsync().Forget());
            messageInput.onSubmit.AddListener(_ => ViewModel.SendRequestAsync().Forget());
            saveNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.SaveNoteAsync().Forget()).AddTo(this);
            noteInput.onSubmit.AddListener(_ => ViewModel.SaveNoteAsync().Forget());
            cancelNoteButton.OnClickAsObservable().Subscribe(_ => ViewModel.CancelEditNote()).AddTo(this);
        }

        private void Render(IReadOnlyList<FriendInfo> friends)
        {
            _rowButtons.Clear();
            for (var i = _list.childCount - 1; i >= 0; i--)
            {
                var child = _list.GetChild(i).gameObject;
                if (child != _emptyLabel.gameObject)
                    Destroy(child);
            }
            _emptyLabel.gameObject.SetActive(friends.Count == 0);

            foreach (var friend in friends)
            {
                var hasNote = !string.IsNullOrEmpty(friend.Note);
                var row = UIBuilder.Row(_list, hasNote ? 96 : 72, background: UIBuilder.RowColor, padding: 16);
                var label = UIBuilder.Label(row, string.Empty, 22, flexible: true);
                label.richText = true;
                label.text = $"{UIBuilder.EscapeRichText(FriendsPageViewModel.DisplayName(friend))}\n" +
                             $"<size=70%><color=#A6ABB8>{friend.PlayerId}</color></size>" +
                             (hasNote ? $"\n<size=75%><i>Note: {UIBuilder.EscapeRichText(friend.Note)}</i></size>" : string.Empty);
                UIBuilder.Size(label, height: hasNote ? 80 : 56, flexibleWidth: 1);

                var note = UIBuilder.Button(row, hasNote ? "Edit note" : "Add note", 130, 44, UIBuilder.SecondaryColor);
                var remove = UIBuilder.Button(row, "Remove", 120, 44, UIBuilder.SecondaryColor);
                var block = UIBuilder.Button(row, "Block", 110, 44, UIBuilder.DangerColor);
                foreach (var button in new Selectable[] { note, remove, block })
                {
                    button.interactable = !ViewModel.IsBusy.CurrentValue;
                    _rowButtons.Add(button);
                }

                var item = friend;
                note.OnClickAsObservable().Subscribe(_ => ViewModel.BeginEditNote(item)).AddTo(row);
                remove.OnClickAsObservable().Subscribe(_ => ViewModel.RemoveAsync(item).Forget()).AddTo(row);
                block.OnClickAsObservable().Subscribe(_ => ViewModel.BlockAsync(item).Forget()).AddTo(row);
            }
        }

        private void BindInput(TMP_InputField field, ReactiveProperty<string> value)
        {
            field.OnValueChangedAsObservable().Subscribe(text => value.Value = text).AddTo(this);
            value.Subscribe(field.SetTextWithoutNotify).AddTo(this);
        }
    }
}
