using System;
using System.Collections.Generic;
using System.Net.Mail;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.Utils;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Auth
{
    public enum LoginFormState
    {
        SignIn,
        SignUp,
        SignedIn
    }

    public class LoginDialogViewModel : UIViewModel
    {
        private readonly ReactiveProperty<bool> _isProcessing = new(false);
        private readonly ReactiveProperty<LoginFormState> _state = new(LoginFormState.SignIn);
        private readonly ReactiveProperty<string> _status = new("Loading sign-in options…");
        private readonly ReactiveProperty<LoginOptions?> _options = new(null);
        private readonly ReactiveProperty<bool> _isOAuthPending = new(false);
        private CancellationTokenSource _oauthCancellation;

        public ReactiveProperty<string> Email { get; } = new(string.Empty);
        public ReactiveProperty<string> Password { get; } = new(string.Empty);
        public ReactiveProperty<string> ConfirmPassword { get; } = new(string.Empty);
        public ReadOnlyReactiveProperty<bool> IsProcessing => _isProcessing;
        public ReadOnlyReactiveProperty<LoginFormState> State => _state;
        public ReadOnlyReactiveProperty<string> Status => _status;
        public ReadOnlyReactiveProperty<LoginOptions?> Options => _options;
        public ReadOnlyReactiveProperty<bool> IsOAuthPending => _isOAuthPending;

        public LoginDialogViewModel()
        {
            // The bootstrap may already have restored a saved session.
            if (AuthService.Instance.ApiClient != null)
                CompleteSignIn(AuthService.Instance.PlayerSession?.Name);
        }

        public async UniTask LoadLoginOptionsAsync(CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var options = await AuthService.Instance.GetLoginOptionsAsync(timeout.Token);
                cancellationToken.ThrowIfCancellationRequested();
                _options.Value = options;
                if (_state.Value == LoginFormState.SignedIn)
                    return;
                _status.Value = options.EmailEnabled || options.OAuthProviders.Count > 0
                    ? string.Empty
                    : "No sign-in methods are available on this device.";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                UseEmailFallback();
            }
            catch (RestApiException) when (!cancellationToken.IsCancellationRequested)
            {
                UseEmailFallback();
            }
        }

        private void UseEmailFallback()
        {
            _options.Value = new LoginOptions(true, true, new List<OAuthProvider>());
            if (_state.Value == LoginFormState.SignedIn)
                return;
            _status.Value = "Could not load sign-in options. You can try signing in with email.";
        }

        public void CancelOAuth() => _oauthCancellation?.Cancel();

        public async UniTask SignInWithOAuthAsync(OAuthProvider provider, CancellationToken cancellationToken = default)
        {
            if (_isProcessing.Value
                || _state.Value == LoginFormState.SignedIn
                || cancellationToken.IsCancellationRequested
                || _options.Value?.OAuthProviders?.Contains(provider) != true)
                return;

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _oauthCancellation = attempt;
            _isProcessing.Value = true;
            _isOAuthPending.Value = true;
            _status.Value = "Complete sign-in in your browser.";
            try
            {
                var user = await AuthService.Instance.SignInWithOAuthAsync(provider, attempt.Token);
                CompleteSignIn(user.email);
            }
            catch (OperationCanceledException) when (attempt.IsCancellationRequested)
            {
                _status.Value = string.Empty;
            }
            catch (AuthException exception)
            {
                _status.Value = exception.Message;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _status.Value = "Could not sign in with the browser. Try again.";
            }
            finally
            {
                _oauthCancellation = null;
                _isOAuthPending.Value = false;
                _isProcessing.Value = false;
            }
        }

        public void SwitchMode()
        {
            if (_isProcessing.Value || _state.Value == LoginFormState.SignedIn ||
                _options.Value?.EmailSignUpEnabled != true)
                return;

            ClearPasswords();
            _status.Value = string.Empty;
            _state.Value = _state.Value == LoginFormState.SignUp ? LoginFormState.SignIn : LoginFormState.SignUp;
        }

        public async UniTask SubmitAsync(CancellationToken cancellationToken = default)
        {
            if (_isProcessing.Value || _state.Value == LoginFormState.SignedIn || cancellationToken.IsCancellationRequested ||
                _options.Value?.EmailEnabled != true)
                return;

            var email = Email.Value?.Trim() ?? string.Empty;
            var password = Password.Value;
            var signUp = _state.Value == LoginFormState.SignUp;
            if (!IsValidEmail(email))
            {
                _status.Value = "Enter a valid email address.";
                return;
            }

            if (string.IsNullOrEmpty(password))
            {
                _status.Value = "Enter a password.";
                return;
            }

            if (signUp && password != ConfirmPassword.Value)
            {
                _status.Value = "The passwords do not match.";
                return;
            }

            _isProcessing.Value = true;
            _status.Value = string.Empty;
            try
            {
                if (signUp)
                {
                    var signedIn = await AuthService.Instance.SignUp(email, password, cancellationToken);
                    if (!signedIn)
                    {
                        ClearPasswords();
                        _state.Value = LoginFormState.SignIn;
                        _status.Value = "Check your email for a confirmation link, then log in.";
                        return;
                    }
                }
                else
                {
                    await AuthService.Instance.Login(email, password, cancellationToken);
                }

                CompleteSignIn(email);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                ClearPasswords();
            }
            catch (AuthException exception)
            {
                _status.Value = exception.Message;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _status.Value = signUp ? "Could not create your account. Try again." : "Could not log in. Try again.";
            }
            finally
            {
                _isProcessing.Value = false;
            }
        }

        private void CompleteSignIn(string email)
        {
            ClearPasswords();
            _state.Value = LoginFormState.SignedIn;
            _status.Value = string.IsNullOrEmpty(email) ? "Signed in." : $"Signed in as {email}.";
        }

        private void ClearPasswords()
        {
            Password.Value = string.Empty;
            ConfirmPassword.Value = string.Empty;
        }

        private static bool IsValidEmail(string email)
        {
            if (email.Length == 0)
                return false;

            try
            {
                return new MailAddress(email).Address == email;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
