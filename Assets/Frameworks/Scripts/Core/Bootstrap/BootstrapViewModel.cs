using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Core.Auth;
using Frameworks.Scripts.Core.Auth.Services;
using Frameworks.Scripts.Core.Home;
using Frameworks.Scripts.Core.UI;
using Frameworks.Scripts.UI;
using Frameworks.Scripts.Utils;
using R3;
using UnityEngine;

namespace Frameworks.Scripts.Core.Bootstrap
{
    public class BootstrapViewModel : UIViewModel
    {
        private const bool CanAutoLogin = false;
        private const bool CanCommandLineLogin = true;
        
        private readonly (string Name, Func<UniTask> Run)[] _steps;
        private readonly ReactiveProperty<float> _loadingProgress = new(0f);
        private readonly ReactiveProperty<string> _loadingMessage = new(string.Empty);
        private readonly ReactiveProperty<bool> _isLoading = new(false);
        private readonly ReactiveProperty<bool> _isFinished = new(false);
        private readonly ReactiveProperty<bool> _isDownloadPaused = new(false);
        private readonly ReactiveProperty<(string Confirm, string Cancel)> _dialogActions = new(("Retry", "Cancel"));
        private UniTaskCompletionSource<bool> _downloadDecision;
        private int _nextStep;

        public ReadOnlyReactiveProperty<float> LoadingProgress => _loadingProgress;
        public ReadOnlyReactiveProperty<string> LoadingMessage => _loadingMessage;
        public ReadOnlyReactiveProperty<bool> ActiveStartButton { get; }
        public ReadOnlyReactiveProperty<bool> ActiveResumeButton { get; }
        public ReadOnlyReactiveProperty<bool> ActiveProgress => _isLoading;
        public ReadOnlyReactiveProperty<bool> ActiveLoadingMessage { get; }
        public ReadOnlyReactiveProperty<bool> ActiveContinueButton => _isFinished;
        public ReadOnlyReactiveProperty<(string Confirm, string Cancel)> DialogActions => _dialogActions;
        public MessageDialogViewModel DialogViewModel { get; } = new();

        public BootstrapViewModel()
        {
            var service = BootstrapService.Instance;
            _steps = new (string, Func<UniTask>)[]
            {
                ("Loading resource catalog", () => service.LoadResourceCatalogAsync()),
                ("Downloading hot update bundles", () => service.DownloadHotUpdateBundlesAsync(ReportDownloadProgress)),
                ("Loading HybridCLR hot update assemblies", () => service.LoadHotUpdateAssembliesAsync()),
                ("Downloading resource bundles", PrepareResourceBundlesAsync),
                // Unity can construct the page before UIManager.Awake sets Instance.
                ("Initializing UI", () => UIManager.Instance.LoadPageAssetReference()),
                ("Signing in", SignInAsync),
                ("Opening start page", OpenStartPageAsync)
            };

            var dialogVisible = DialogViewModel.IsVisible.AddTo(Disposables);
            var canRunSteps = _isLoading.CombineLatest(_isFinished, dialogVisible,
                    (loading, finished, visible) => !loading && !finished && !visible)
                .ToReadOnlyReactiveProperty().AddTo(Disposables);
            ActiveStartButton = canRunSteps.CombineLatest(_isDownloadPaused, (ready, paused) => ready && !paused)
                .ToReadOnlyReactiveProperty().AddTo(Disposables);
            ActiveResumeButton = canRunSteps.CombineLatest(_isDownloadPaused, (ready, paused) => ready && paused)
                .ToReadOnlyReactiveProperty().AddTo(Disposables);
            ActiveLoadingMessage = _isLoading.CombineLatest(_isDownloadPaused, (loading, paused) => loading || paused)
                .ToReadOnlyReactiveProperty().AddTo(Disposables);

            DialogViewModel.OnConfirm = () =>
            {
                if (_downloadDecision != null)
                    _downloadDecision.TrySetResult(true);
                else
                    RetryAsync().Forget();

                return true;
            };
            DialogViewModel.OnClose = () =>
            {
                _downloadDecision?.TrySetResult(false);
                return true;
            };
        }

        public async UniTask StartOrResumeAsync()
        {
            if (!ActiveStartButton.CurrentValue && !ActiveResumeButton.CurrentValue)
                return;

            _isLoading.Value = true;
            _isDownloadPaused.Value = false;

            try
            {
                while (_nextStep < _steps.Length)
                {
                    var step = _steps[_nextStep];
                    var stepMessage = FormatStep(_nextStep);
                    _loadingProgress.Value = 0f;
                    _loadingMessage.Value = stepMessage;

                    try
                    {
                        await step.Run();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError($"Bootstrap failed during {stepMessage}\n{exception}");
                        DialogViewModel.SetMessage($"{stepMessage} failed.\n{exception.Message}");
                        DialogViewModel.Show("Bootstrap failed");
                        return;
                    }

                    if (_isDownloadPaused.Value)
                        return;

                    _nextStep++;
                    _loadingProgress.Value = 1f;
                    if (_nextStep < _steps.Length)
                    {
                        await UniTask.Delay(500);
                    }
                }

                _isFinished.Value = true;
            }
            finally
            {
                _isLoading.Value = false;
            }
        }

        private async UniTask RetryAsync()
        {
            // Let Confirm close the dialog before the retry can report another failure.
            await UniTask.Yield();
            await StartOrResumeAsync();
        }

        private string FormatStep(int index) => $"[{index + 1}/{_steps.Length}] {_steps[index].Name}";

        private UniTask PrepareResourceBundlesAsync()
        {
            _loadingMessage.Value = $"[{_nextStep + 1}/{_steps.Length}] Checking resource download size";
            return BootstrapService.Instance.DownloadResourceBundlesAsync(
                ReportDownloadProgress, confirmDownload: ConfirmResourceDownloadAsync);
        }

        private async UniTask<bool> ConfirmResourceDownloadAsync(long totalBytes)
        {
            _downloadDecision = new UniTaskCompletionSource<bool>();
            _dialogActions.Value = ("Download", "Skip");
            DialogViewModel.SetMessage($"Downloading resource bundles requires {FormatDownloadSize(totalBytes)}.\n" +
                                       "Skip to pause startup and check again later.");
            DialogViewModel.Show("Download resources?");

            var shouldDownload = await _downloadDecision.Task;
            // Let the dialog close before the next operation can open it again.
            await UniTask.Yield();
            _downloadDecision = null;
            _dialogActions.Value = ("Retry", "Cancel");
            if (shouldDownload)
            {
                _loadingMessage.Value = FormatStep(_nextStep);
            }
            else
            {
                _loadingMessage.Value = $"[{_nextStep + 1}/{_steps.Length}] Resource download paused\n" +
                                        "Click anywhere to continue";
                _isDownloadPaused.Value = true;
            }

            return shouldDownload;
        }

        private static string FormatDownloadSize(long bytes)
        {
            const double bytesPerKiB = 1024;
            const double bytesPerMiB = 1024 * bytesPerKiB;
            const double bytesPerGiB = 1024 * bytesPerMiB;

            if (bytes >= bytesPerGiB)
                return $"{bytes / bytesPerGiB:N2} GiB";
            if (bytes >= bytesPerMiB)
                return $"{bytes / bytesPerMiB:N1} MiB";
            if (bytes >= bytesPerKiB)
                return $"{bytes / bytesPerKiB:N1} KiB";
            return $"{bytes:N0} bytes";
        }

        private void ReportDownloadProgress(float progress, long downloadedBytes, long totalBytes)
        {
            _loadingProgress.Value = progress;
            _loadingMessage.Value = $"{FormatStep(_nextStep)} ({downloadedBytes}/{totalBytes} bytes)";
        }

        private static readonly TimeSpan AutoLoginTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan CommandLineLoginTimeout = TimeSpan.FromSeconds(15);
        private const string LoginEmailArg = "--login-email";
        private const string LoginPasswordArg = "--login-password";

        // A successful sign-in raises AuthService.SignedIn (which also tries to rejoin a saved match).
        private async UniTask SignInAsync()
        {
            if (AuthService.Instance.ApiClient != null)
                return;

            if (CanCommandLineLogin)
            {
                var email = ReadArg(LoginEmailArg);
                var password = ReadArg(LoginPasswordArg);
                if (email != null || password != null)
                {
                    await CommandLineLoginAsync(email, password);
                    return;
                }
            }

            if (CanAutoLogin)
            {
                // Restores the saved session, if any. Never fails the bootstrap: without a session the Login page asks for one.
                using var timeout = new CancellationTokenSource(AutoLoginTimeout);
                if (!await AuthService.Instance.AutoLogin(timeout.Token))
                    Debug.Log("No saved session could be restored; showing the Login page.");
            }
        }

        // --login-email/--login-password replace both auto login and the Login page. Any failure terminates the app.
        private async UniTask CommandLineLoginAsync(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
                await TerminateAsync($"Command-line login needs both {LoginEmailArg} and {LoginPasswordArg}.");

            using var timeout = new CancellationTokenSource(CommandLineLoginTimeout);
            try
            {
                await AuthService.Instance.Login(email.Trim(), password, timeout.Token);
            }
            catch (Exception exception)
            {
                // Never log the password.
                var reason = timeout.IsCancellationRequested ? "timed out" : exception.Message;
                await TerminateAsync($"Command-line login as {email.Trim()} failed: {reason}");
            }
            Debug.Log($"Signed in from the command line as {email.Trim()}.");
        }

        // Returns the value after the flag, or null when the flag is absent or has no value.
        private static string ReadArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var present = Array.FindIndex(args, arg => arg.Equals(name, StringComparison.OrdinalIgnoreCase)) >= 0;
            if (!present)
                return null;
            var value = CliUtils.GetArgValue<string>(name, null);
            // "--login-email --login-password x": the next token is another flag, not a value.
            return value == null || value.StartsWith("--", StringComparison.Ordinal) ? string.Empty : value;
        }

        private static async UniTask TerminateAsync(string message)
        {
            Debug.LogError(message);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(1);
#endif
            // Quitting takes effect at the end of the frame: never let the bootstrap continue.
            await UniTask.Never(CancellationToken.None);
        }

        // Home when the sign-in step succeeded (saved session or command line), otherwise the Login page,
        // which opens Home itself after sign-in.
        private static UniTask OpenStartPageAsync()
        {
            if (AuthService.Instance.ApiClient != null)
                UIManager.Instance.ShowPage<HomePage>(replaceCurrent: true);
            else
                UIManager.Instance.ShowPage<LoginPage>(replaceCurrent: true);
            return UniTask.CompletedTask;
        }
    }
}
