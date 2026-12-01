using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace plugin
{
    internal class OAuthService
    {
        private const string OAuthStateKey = "state";
        private const string OAuthCodeKey = "code";
        private const string ErrorKey = "error";

        private readonly MusicBrainzWebService musicBrainzService;

        private const string LoopbackUri = "http://127.0.0.1:8080/mbsync/auth/";
        private const string LoopbackSuffix = "mbsync/auth/";

        private byte[] _codeVerifier = new byte[32];

        public List<string> MetaBrainzOAuthScopes = new List<string>
        {
            "profile",
            "musicbrainz:tag",
            "musicbrainz:rating"
        };
        private Dictionary<string, string> _states = new Dictionary<string, string>();

        public OAuthService(MusicBrainzWebService musicBrainzService)
        {
            this.musicBrainzService = musicBrainzService;
            // TODO allow port rotation
        }

        public string GetAuthenticationURL()
        {
            Dictionary<string, string> queryParams = new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "client_id", musicBrainzService.OAuthClientId },
                { "scope", string.Join(" ", MetaBrainzOAuthScopes) },
                { "redirect_uri", LoopbackUri },
                { "code_challenge_method", "S256" },
                { "code_challenge", CreateCodeChallenge() },
                { "access_type", "offline" },
                { "state", CreateAuthState(LoopbackUri) },
            };

            string authURL =
                $"https://{musicBrainzService.MetaBrainzServerUri}/oauth2/authorize?";
            byte paramCounter = 0;
            foreach (KeyValuePair<string, string> pair in queryParams)
            {
                authURL +=
                    ((paramCounter == 0) ? string.Empty : "&")
                    + pair.Key + "=" + pair.Value;
                paramCounter++;
            }
            return authURL;
        }

        private async Task<HttpListenerContext> WaitForCallbackAsync(HttpListener listener, CancellationToken ct)
        {

            using (ct.Register(() => listener.Close()))
            {
                try
                {
                    return await listener.GetContextAsync();
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }

            }
        }

        public async Task InitiateOAuthAsync(CancellationToken ct)
        {
            HttpListener listener = new HttpListener();
            listener.Prefixes.Add(LoopbackUri);
            listener.Start();
            Debug.WriteLine("[OAuthService] Started listener request (async)");
            try
            {
                HttpListenerContext context = await WaitForCallbackAsync(listener, ct);
                await ProcessOAuthListenAsync(context, LoopbackUri);
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine("[OAuthService] Operation was cancelled.");
                musicBrainzService.OnOAuthLoginCancelled();
            }
            finally
            {
                listener.Close();
            }
        }

        private async Task ProcessOAuthListenAsync(HttpListenerContext context, string redirectUrl)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;
            response.KeepAlive = false;
            List<string> bodyLog = new List<string>();
            try
            {

                if (request.Url.OriginalString.Contains(LoopbackSuffix))
                {
                    foreach (string s in request.QueryString.AllKeys)
                    {
                        Debug.WriteLine(s + "=" + request.QueryString[s]);
                    }

                    // TODO convert to const: state, code, error
                    string OAuthCode = string.Empty;
                    if (request.QueryString.AllKeys.Contains(OAuthStateKey))
                    {
                        string state = request.QueryString[OAuthStateKey];
                        string callback = VerifyAuthState(state);
                        if (!string.IsNullOrEmpty(callback))
                        {
#if DEBUG
                            bodyLog.Add($"State access worked. Callback: {callback}");
#endif

                            if (request.QueryString.AllKeys.Contains(OAuthCodeKey))
                            {
                                OAuthCode = request.QueryString[OAuthCodeKey];
                            }

                        }
                        else
                        {
                            throw new Exception("Callback was missing from the current state or state did not exist in the first place.");
                        }
                    }

                    if (!string.IsNullOrEmpty(OAuthCode))
                    {
                        
                        await musicBrainzService.AuthenticateUser(OAuthCode, LoopbackUri, System.Text.Encoding.ASCII.GetString(_codeVerifier));
                        bodyLog.Add("Successfully logged into MetaBrainz. You can go back to MusicBee.");
                    }
                    else
                    {
                        if (request.QueryString.AllKeys.Contains(ErrorKey))
                            throw new Exception(WebUtility.HtmlEncode(request.QueryString[ErrorKey]));
                        throw new Exception("Error: No authentication code received.");
                    }
                }
                else
                {
                    throw new Exception("Attempting to access an invalid endpoint.");
                }
            }
            catch (JsonReaderException _)
            {
                string error = CreateErrorHtml("Couldn't parse login details. It's likely you've hit MusicBrainz's anti-bot verifier. Try again later.");
                bodyLog.Add(error);
                _states.Clear();
                musicBrainzService.OnOAuthLoginCancelled();
            }
            // TODO catch OAuth exceptions separately.
            catch (Exception e)
            {
                string error = CreateErrorHtml(e);
                bodyLog.Add(error);

                _states.Clear();
                musicBrainzService.OnOAuthLoginCancelled();
            }
            finally
            {
                string responseStyle = @"
                    body {
                        background-color: grey;
                    }
                    #main {
                        border: 3px solid black;
                        background-color: white;
                        padding:1em;
                    }
                    #error-title {
                        color:#AA0000;
                    }
                    .code {
                    font-family: monospace;
                    }
                ";
                string responseString = @"<html>
                    <head>
                    <style>
                    {1}
                    </style>
                    <title>mb_MusicBrainzSync</title>
                    </head>
                    <body>
                    <div id=@main@>
                    {0}
                    </div>
                    </body>
                    </html>";
                responseString = string.Format(responseString, string.Join("<br/>", bodyLog), responseStyle);
                responseString = responseString.Replace('@', '"');
                byte[] buffer = System.Text.Encoding.UTF8.GetBytes(responseString);
                response.ContentLength64 = buffer.Length;
                System.IO.Stream output = response.OutputStream;
                output.Write(buffer, 0, buffer.Length);
                output.Close();
            }
        }

        private string CreateErrorHtml(string message)
        {
            string errorLog = @"
                    <div class=@error-message@>
                       <b id=@error-title@>Error: OAuth did not work due to an error. Try authenticating again.</b>
                        <p>{0}</p>
                    </div>
                ";
            
            errorLog = string.Format(errorLog, WebUtility.HtmlEncode(message)).Replace('@', '"');
            return errorLog;
            //bodyLog.Add(errorLog);
        }
        private string CreateErrorHtml(Exception e)
        {
            string errorLog = @"
                    <div class=@error-message@>
                       <b id=@error-title@>Error: OAuth did not work due to a caught exception. Try authenticating again.</b>
                        <p>Message: <span class=@code@>{0}</span></p>
                    </div>
                ";

            errorLog = string.Format(errorLog, WebUtility.HtmlEncode(e.Message)).Replace('@', '"');

#if DEBUG
            string stackLog = @"
                    <div class=@error-message@>
                       <b>Stack trace:</b>
                        <p class=@code@>{0}</p>
                    </div>
                ";
            stackLog = string.Format(stackLog, WebUtility.HtmlEncode(e.StackTrace)).Replace('@', '"');
            errorLog = errorLog + stackLog;
#endif

            return errorLog;
            //bodyLog.Add(errorLog);
        }
        private string CreateCodeChallenge()
        {
            byte[] randomBytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(randomBytes);
            }

            string codeVerifier = Convert.ToBase64String(randomBytes);
            codeVerifier = codeVerifier.Replace('+', '-').Replace('/', '_').TrimEnd('=');
            _codeVerifier = System.Text.Encoding.ASCII.GetBytes(codeVerifier);
            byte[] codeChallenge = EncodeS256(_codeVerifier);
            return Encoding.ASCII.GetString(codeChallenge);
        }

        private byte[] EncodeS256(byte[] input)
        {
            byte[] bytes = new byte[input.Length];
            using (SHA256 hash = SHA256.Create())
            {
                bytes = hash.ComputeHash(input);
            }

            string hashBase64 = Convert.ToBase64String(bytes);
            hashBase64 = hashBase64.Replace('+', '-').Replace('/', '_').TrimEnd('=');
            return Encoding.UTF8.GetBytes(hashBase64);
        }

        private string CreateAuthState(string callback)
        {
            string token = string.Empty;
            byte[] tokenBytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(tokenBytes);
            }
            token = Convert.ToBase64String(tokenBytes);
            token = token.Replace('+', '-').Replace('/', '_').Replace('#', '_').TrimEnd('=');
            _states.Add(token, callback);
            return token;
        }

        private string VerifyAuthState(string state)
        {
            try
            {
                if (_states.TryGetValue(state, out string callback))
                {
                    _states.Remove(state);
                    return callback;
                }
            }
            catch (Exception e)
            {
                Debug.WriteLine($"[OAuthService] Error: {e.Message}");
                throw;
            }
            throw new Exception();
        }
    }
}
