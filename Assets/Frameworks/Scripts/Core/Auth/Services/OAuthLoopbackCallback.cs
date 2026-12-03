using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Frameworks.Scripts.Core.Auth.Services
{
    internal sealed class OAuthLoopbackCallback : IDisposable
    {
        private static readonly TimeSpan CallbackTimeout = TimeSpan.FromMinutes(3);
        private readonly HttpListener _listener;

        public Uri RedirectUri { get; }
        public string CodeVerifier { get; }
        public string CodeChallenge { get; }

        private OAuthLoopbackCallback(HttpListener listener, Uri redirectUri, string codeVerifier, string codeChallenge)
        {
            _listener = listener;
            RedirectUri = redirectUri;
            CodeVerifier = codeVerifier;
            CodeChallenge = codeChallenge;
        }

        public static OAuthLoopbackCallback Start()
        {
            if (!HttpListener.IsSupported)
                throw new AuthException("This platform cannot open a local browser callback.", "oauth_callback_unavailable");

            using var random = RandomNumberGenerator.Create();
            var verifierBytes = new byte[32];
            var pathBytes = new byte[16];
            var portBytes = new byte[2];
            random.GetBytes(verifierBytes);
            random.GetBytes(pathBytes);
            var verifier = Base64Url(verifierBytes);
            var path = Base64Url(pathBytes);
            using var sha256 = SHA256.Create();
            var challenge = Base64Url(sha256.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            // HttpListener requires an explicit port. Retry in case another process owns it.
            HttpListenerException lastError = null;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                random.GetBytes(portBytes);
                var port = 49152 + (BitConverter.ToUInt16(portBytes, 0) & 0x3fff);
                var uri = new Uri($"http://127.0.0.1:{port}/oauth/callback/{path}/");
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add(uri.AbsoluteUri);
                    listener.Start();
                    return new OAuthLoopbackCallback(listener, uri, verifier, challenge);
                }
                catch (HttpListenerException exception)
                {
                    lastError = exception;
                    listener.Close();
                }
            }

            throw new AuthException(
                $"Could not open a local browser callback. {lastError?.Message}", "oauth_callback_unavailable");
        }

        public async UniTask<string> ReceiveCodeAsync(CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(CallbackTimeout);
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync().AsUniTask()
                        .AttachExternalCancellation(timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();

                    var request = context.Request;
                    if (request.HttpMethod != "GET" || request.Url?.GetLeftPart(UriPartial.Path) != RedirectUri.AbsoluteUri)
                    {
                        await ReplyAsync(context.Response, HttpStatusCode.NotFound, "Not found.", timeout.Token);
                        continue;
                    }

                    var error = request.QueryString["error"];
                    var codes = request.QueryString.GetValues("code");
                    var code = codes?.Length == 1 ? codes[0] : null;
                    if (error != null || !Guid.TryParseExact(code, "D", out _))
                    {
                        await ReplyAsync(context.Response, HttpStatusCode.BadRequest,
                            "Sign-in did not complete. Return to the game to try again.", timeout.Token);
                        throw new AuthException(
                            error == "access_denied" ? "Browser sign-in was denied." : "Browser sign-in could not be completed.",
                            "oauth_callback_failed");
                    }

                    await ReplyAsync(context.Response, HttpStatusCode.OK, "Return to the game to finish signing in.", timeout.Token);
                    return code;
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                await UniTask.SwitchToMainThread();
                cancellationToken.ThrowIfCancellationRequested();
                throw new AuthException("Browser sign-in timed out. Try again.", "oauth_callback_timeout");
            }
        }

        private static async UniTask ReplyAsync(
            HttpListenerResponse response, HttpStatusCode status, string message, CancellationToken cancellationToken)
        {
            var bytes = Encoding.UTF8.GetBytes(message);
            response.StatusCode = (int)status;
            response.ContentType = "text/plain; charset=utf-8";
            response.ContentLength64 = bytes.Length;
            response.KeepAlive = false;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            try
            {
                await response.OutputStream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).AsUniTask()
                    .AttachExternalCancellation(cancellationToken);
            }
            catch (IOException)
            {
                // The browser may close after delivering the callback.
            }
            finally
            {
                response.Close();
            }
        }

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public void Dispose() => _listener.Close();
    }
}
