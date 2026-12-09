// Server-only: compiled into Dedicated Server builds (UNITY_SERVER) and the editor; excluded from client player builds.
#if UNITY_SERVER || UNITY_EDITOR
using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Serialization;

namespace Frameworks.Scripts.Core.Networks
{
    public static class ConnectionTokenVerifier
    {
        public static bool VerifyToken(string token, string publicJwks, string issuer, string audience,
            Guid matchId, out string playerId, out string tokenId, out long expiresAt)
        {
            playerId = null;
            tokenId = null;
            expiresAt = 0;
            if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 ||
                string.IsNullOrWhiteSpace(publicJwks) || string.IsNullOrWhiteSpace(issuer) ||
                string.IsNullOrWhiteSpace(audience) || matchId == Guid.Empty)
                return false;

            try
            {
                var parts = token.Split('.');
                if (parts.Length != 3)
                    return false;
                var header = JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(Decode(parts[0])));
                if (header == null || header.alg != "RS256" || header.typ != "JWT" ||
                    string.IsNullOrWhiteSpace(header.kid))
                    return false;

                var keySet = JsonUtility.FromJson<KeySet>(publicJwks);
                if (keySet?.keys == null)
                    return false;
                PublicKey key = null;
                foreach (var candidate in keySet.keys)
                {
                    if (candidate == null || candidate.kid != header.kid)
                        continue;
                    if (key != null)
                        return false;
                    key = candidate;
                }
                if (key == null || key.kty != "RSA" || key.alg != "RS256" || key.use != "sig")
                    return false;
                var modulus = Decode(key.n);
                if (modulus.Length < 256 || modulus.Length > 512)
                    return false;
                using var rsa = RSA.Create();
                rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = Decode(key.e) });
                if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Decode(parts[2]),
                        HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    return false;

                var claims = JsonUtility.FromJson<Claims>(Encoding.UTF8.GetString(Decode(parts[1])));
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                const int clockSkew = 5;
                if (claims == null || claims.iss != issuer || claims.aud != audience ||
                    claims.purpose != "server_connect" ||
                    !Guid.TryParse(claims.matchID, out var claimedMatch) || claimedMatch != matchId ||
                    !Guid.TryParse(claims.sub, out var claimedPlayer) || claimedPlayer == Guid.Empty ||
                    string.IsNullOrWhiteSpace(claims.jti) ||
                    claims.iat <= 0 || claims.nbf <= 0 || claims.exp <= claims.nbf || claims.exp <= claims.iat ||
                    claims.iat > now + clockSkew || claims.nbf > now + clockSkew || claims.exp <= now - clockSkew ||
                    claims.exp > claims.iat + 120)
                    return false;

                playerId = claimedPlayer.ToString("D");
                tokenId = claims.jti;
                expiresAt = claims.exp;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is FormatException ||
                                       ex is CryptographicException || ex is NotSupportedException)
            {
                return false;
            }
        }

        private static byte[] Decode(string value)
        {
            if (string.IsNullOrEmpty(value))
                throw new FormatException("Missing base64url value.");
            foreach (var c in value)
            {
                if (!(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z') &&
                    !(c >= '0' && c <= '9') && c != '-' && c != '_')
                    throw new FormatException("Invalid base64url value.");
            }
            var padded = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
        }

        [Serializable]
        private sealed class Header
        {
            public string alg;
            public string typ;
            public string kid;
        }

        [Serializable]
        private sealed class Claims
        {
            public string iss;
            public string aud;
            public string sub;
            [FormerlySerializedAs("match_id")] public string matchID;
            public string purpose;
            public string jti;
            public long iat;
            public long nbf;
            public long exp;
        }

        [Serializable]
        private sealed class KeySet
        {
            public PublicKey[] keys;
        }

        [Serializable]
        private sealed class PublicKey
        {
            public string kty;
            public string kid;
            public string alg;
            public string use;
            public string n;
            public string e;
        }
    }
}
#endif
