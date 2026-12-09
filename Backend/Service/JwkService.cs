using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Service;

public sealed class JwkService : IDisposable
{
    private readonly RSA _key;
    private readonly object _sync = new();

    public string KeyId { get; }
    public JsonElement PublicJwks { get; }

    public JwkService(IConfiguration configuration)
    {
        var json = configuration["Jwk:PrivateKey"];
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Jwk__PrivateKey must contain a private RS256 RSA JWK JSON object.");

        _key = LoadKey(json, out var keyId, out var publicJwks);
        KeyId = keyId;
        PublicJwks = publicJwks;
    }

    internal byte[] Sign(byte[] data)
    {
        // RSA instances are not guaranteed thread-safe; issuance uses this singleton.
        lock (_sync)
            return _key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    public void Dispose()
    {
        lock (_sync)
            _key.Dispose();
    }

    private static RSA LoadKey(string json, out string keyId, out JsonElement publicJwks)
    {
        RSA? key = null;
        var parameters = new RSAParameters();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException();

            var jwk = document.RootElement;
            if (jwk.GetProperty("kty").GetString() != "RSA" ||
                (jwk.TryGetProperty("alg", out var alg) && alg.GetString() != "RS256") ||
                (jwk.TryGetProperty("use", out var use) && use.GetString() != "sig"))
                throw new FormatException();

            keyId = jwk.GetProperty("kid").GetString()!;
            if (string.IsNullOrWhiteSpace(keyId))
                throw new FormatException();

            parameters.Modulus = Decode(jwk.GetProperty("n").GetString());
            parameters.Exponent = Decode(jwk.GetProperty("e").GetString());
            parameters.D = Decode(jwk.GetProperty("d").GetString());
            parameters.P = Decode(jwk.GetProperty("p").GetString());
            parameters.Q = Decode(jwk.GetProperty("q").GetString());
            parameters.DP = Decode(jwk.GetProperty("dp").GetString());
            parameters.DQ = Decode(jwk.GetProperty("dq").GetString());
            parameters.InverseQ = Decode(jwk.GetProperty("qi").GetString());
            key = RSA.Create();
            key.ImportParameters(parameters);
            if (key.KeySize < 2048)
                throw new CryptographicException();

            using var publicKey = RSA.Create();
            publicKey.ImportParameters(new RSAParameters { Modulus = parameters.Modulus, Exponent = parameters.Exponent });
            var challenge = RandomNumberGenerator.GetBytes(32);
            var signature = key.SignData(challenge, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (!publicKey.VerifyData(challenge, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw new CryptographicException();

            // Explicit allowlist: never serialize the source private JWK into the response.
            publicJwks = JsonSerializer.SerializeToElement(new
            {
                keys = new[] { new { kty = "RSA", alg = "RS256", use = "sig", kid = keyId,
                    n = Encode(parameters.Modulus), e = Encode(parameters.Exponent) } }
            });
            return key;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or
                   KeyNotFoundException or InvalidOperationException or ArgumentException or
                   CryptographicException or NotSupportedException)
        {
            key?.Dispose();
            // Do not include JSON values or inner exceptions, which may contain private material.
            throw new InvalidOperationException("Jwk__PrivateKey must contain a valid private RS256 RSA JWK JSON object of at least 2048 bits with a key ID and matching public/private material.");
        }
        finally
        {
            ClearPrivateParameters(parameters);
        }
    }

    internal static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Any(c =>
                !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new FormatException();

        var bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));
        if (bytes.Length == 0 || Encode(bytes) != value)
            throw new FormatException();
        return bytes;
    }

    private static void ClearPrivateParameters(RSAParameters parameters)
    {
        foreach (var value in new[] { parameters.D, parameters.P, parameters.Q, parameters.DP, parameters.DQ, parameters.InverseQ })
            if (value is not null)
                CryptographicOperations.ZeroMemory(value);
    }
}
