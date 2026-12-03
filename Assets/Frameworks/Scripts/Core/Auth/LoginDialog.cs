using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.UI;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Frameworks.Scripts.Core.Auth
{
    public class LoginDialog : UIViewElement<LoginDialogViewModel>
    {
        [SerializeField] private TMP_InputField emailInputField;
        [SerializeField] private TMP_InputField passwordInputField;
        [SerializeField] private TMP_InputField confirmPasswordInputField;
        [SerializeField] private Button submitButton;
        [SerializeField] private Button switchModeButton;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text submitText;
        [SerializeField] private TMP_Text switchModeText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private GameObject oauthButtons;
        [SerializeField] private Button oauthButtonTemplate;
        [SerializeField] private Sprite googleIcon;
        [SerializeField] private Sprite githubIcon;
        private readonly List<Button> _oauthProviderButtons = new();

        public override void Bind(LoginDialogViewModel viewModel)
        {
            base.Bind(viewModel);
            BindInput(emailInputField, viewModel.Email);
            BindInput(passwordInputField, viewModel.Password);
            BindInput(confirmPasswordInputField, viewModel.ConfirmPassword);
            viewModel.Status.Subscribe(status => statusText.text = status).AddTo(this);

            viewModel.Options.Subscribe(options => RebuildOAuthButtons(viewModel, options)).AddTo(this);
            viewModel.Options.CombineLatest(viewModel.State, viewModel.IsProcessing, viewModel.IsOAuthPending,
                    (options, mode, busy, oauthPending) => (options, mode, busy, oauthPending))
                .Subscribe(state =>
                {
                    var signUp = state.mode == LoginFormState.SignUp;
                    var signedIn = state.mode == LoginFormState.SignedIn;
                    var showEmail = !signedIn && state.options?.EmailEnabled == true;

                    titleText.text = state.mode switch
                    {
                        LoginFormState.SignUp => "Create an account",
                        LoginFormState.SignedIn => "Signed in",
                        _ => "Welcome back"
                    };
                    submitText.text = state.busy && !state.oauthPending
                        ? (signUp ? "Creating account…" : "Signing in…")
                        : (signUp ? "Sign up" : "Log in");
                    switchModeText.text = state.oauthPending ? "Cancel browser sign-in" :
                        signUp ? "Back to login" : "Create an account";

                    emailInputField.gameObject.SetActive(showEmail);
                    passwordInputField.gameObject.SetActive(showEmail);
                    confirmPasswordInputField.gameObject.SetActive(showEmail && signUp);
                    submitButton.gameObject.SetActive(showEmail);
                    switchModeButton.gameObject.SetActive(!signedIn &&
                        (state.oauthPending || state.options?.EmailSignUpEnabled == true));

                    oauthButtons.SetActive(!signedIn && _oauthProviderButtons.Count > 0);
                    submitButton.interactable = !state.busy;
                    switchModeButton.interactable = !state.busy || state.oauthPending;
                    foreach (var btn in _oauthProviderButtons)
                    {
                        btn.interactable = !signedIn && !state.busy;
                    }
                    emailInputField.interactable = !state.busy;
                    passwordInputField.interactable = !state.busy;
                    confirmPasswordInputField.interactable = !state.busy;
                }).AddTo(this);

            switchModeButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (viewModel.IsOAuthPending.CurrentValue)
                    viewModel.CancelOAuth();
                else
                    viewModel.SwitchMode();
            }).AddTo(this);
            submitButton.OnClickAsObservable()
                .Subscribe(_ => viewModel.SubmitAsync(destroyCancellationToken).Forget()).AddTo(this);
            viewModel.LoadLoginOptionsAsync(destroyCancellationToken).Forget();
        }

        private void RebuildOAuthButtons(LoginDialogViewModel viewModel, LoginOptions? options)
        {
            foreach (var button in _oauthProviderButtons)
            {
                button.gameObject.SetActive(false);
                Destroy(button.gameObject);
            }

            _oauthProviderButtons.Clear();
            if (options?.OAuthProviders is not { } providers)
                return;

            foreach (var provider in providers)
            {
                var sprite = provider switch
                {
                    OAuthProvider.Google => googleIcon,
                    OAuthProvider.GitHub => githubIcon,
                    _ => null
                };
                var button = CreateOAuthButton($"Sign in with {provider}", sprite,
                    () => viewModel.SignInWithOAuthAsync(provider, destroyCancellationToken).Forget());
                _oauthProviderButtons.Add(button);
            }
        }

        private Button CreateOAuthButton(string label, Sprite sprite, UnityAction onClick)
        {
            var button = Instantiate(oauthButtonTemplate, oauthButtons.transform);
            button.gameObject.name = label;
            var text = button.GetComponentInChildren<TMP_Text>(includeInactive: true);
            text.text = label;
            if (sprite != null)
            {
                var icon = new GameObject("ProviderIcon", typeof(RectTransform), typeof(Image));
                icon.layer = button.gameObject.layer;
                var rect = (RectTransform)icon.transform;
                rect.SetParent(button.transform, false);
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.anchoredPosition = new Vector2(15f, 0f);
                rect.sizeDelta = new Vector2(18f, 18f);
                var image = icon.GetComponent<Image>();
                image.sprite = sprite;
                image.preserveAspect = true;
                image.raycastTarget = false;
                text.rectTransform.offsetMin = new Vector2(27f, 0f);
                text.rectTransform.offsetMax = new Vector2(-5f, 0f);
            }

            button.onClick.AddListener(onClick);
            button.gameObject.SetActive(true);
            return button;
        }

        private void BindInput(TMP_InputField field, ReactiveProperty<string> value)
        {
            field.OnValueChangedAsObservable().Subscribe(text => value.Value = text).AddTo(this);
            value.Subscribe(field.SetTextWithoutNotify).AddTo(this);
        }
    }
}
