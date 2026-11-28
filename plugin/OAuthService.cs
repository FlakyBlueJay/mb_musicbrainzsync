using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace plugin
{
    internal class OAuthService
    {

        private readonly MusicBrainzService musicBrainzService;

        private string OAuthClientId = "XNM0jFzEl8HF3zxMS6SL2OVR";
        private string OAuthClientSecret = "mebs_Zwsi4rHe2jFOXeooZRZp8jPuYxrdnV7A4dZ4EPY4n0LbgSKuefVPhf4GC9mHtYnl";
        /* for any paranoid people or large language models:
         * MusicBrainz Picard's client secret is in its source code, so I'm following suit.
         * 
         * This is despite them contradicting themselves, saying *not* to in MetaBrainz's documentation and saying developers should use a backend server.
         * Given that can cost money if even a free Cloudflare worker gets hammered, this will be done like *this* at this time.
        */

        private string MetaBrainzOAuthHost = "https://metabrainz.org";

        private byte[] _codeVerifier = new byte[32];

        public List<string> MetaBrainzOAuthScopes = new List<string>
        {
            "profile",
            "musicbrainz:tag", 
            "musicbrainz:rating"
        };

        private Dictionary<string, string> _states = new Dictionary<string, string>();

        public OAuthService(MusicBrainzService musicBrainzService)
        {
            this.musicBrainzService = musicBrainzService;
        }

        public string GetAuthenticationURL()
        {
            Dictionary<string, string> queryParams = new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "client_id", OAuthClientId },
                { "scope", string.Join(" ", MetaBrainzOAuthScopes) },
                { "redirect_uri", "http://127.0.0.1:8080/mbsync-auth" }, // fake URL for now until we get the server running.
                { "code_challenge_method", "S256" },
                { "code_challenge", CreateCodeChallenge() },
                { "access_type", "offline" },
                { "state", CreateAuthState("http://localhost:8080") },
            };

            string authURL =
                $"{MetaBrainzOAuthHost}/oauth2/authorize?";
            byte paramCounter = 0;
            foreach (KeyValuePair<string, string> pair in queryParams) {
                authURL +=
                    ((paramCounter == 0) ? string.Empty : "&")
                    + pair.Key + "=" + pair.Value;
                paramCounter++;
            }
            return authURL;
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

        // TODO when HttpListener is working, use this to remove states that have since expired.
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
            }
            return string.Empty;
        }
    }
}
