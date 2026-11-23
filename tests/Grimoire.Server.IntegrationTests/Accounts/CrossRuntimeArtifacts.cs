using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Synthetic Phoenix and Boruta artifacts in their real formats (design Decision 14):
/// Plug-signed cookies, the raw session token and SHA-256 magic-link digest that
/// <c>phx.gen.auth</c> keeps in <c>users_tokens</c>, opaque Boruta tokens, and a compact
/// RS512 JWS signed by a key the target never provisioned.
/// </summary>
internal static class CrossRuntimeArtifacts
{
    /// <summary>Phoenix's Plug session cookie (<c>GrimoireWeb.Endpoint</c>).</summary>
    public const string PhoenixSessionCookie = "_grimoire_key";

    /// <summary>Phoenix's signed remember-me cookie (<c>GrimoireWeb.UserAuth</c>).</summary>
    public const string PhoenixRememberMeCookie = "_grimoire_web_user_remember_me";

    /// <summary>32 random bytes, as <c>phx.gen.auth</c> builds session and email tokens.</summary>
    public static byte[] RandomToken() => RandomNumberGenerator.GetBytes(32);

    public static string Base64Url(byte[] value) => WebEncoders.Base64UrlEncode(value);

    /// <summary>
    /// A <c>Plug.Crypto.MessageVerifier</c> HS256 value: <c>SFMyNTY</c>, the base64url
    /// External Term Format payload, and an HMAC under a Phoenix-side secret.
    /// </summary>
    public static string PlugSigned(byte[] termToBinary)
    {
        const string protectedHeader = "SFMyNTY";
        var payload = Base64Url(termToBinary);
        var signature = HMACSHA256.HashData(
            RandomNumberGenerator.GetBytes(64),
            Encoding.ASCII.GetBytes($"{protectedHeader}.{payload}"));
        return $"{protectedHeader}.{payload}.{Base64Url(signature)}";
    }

    /// <summary>The session map <c>%{"user_token" => token}</c> in External Term Format.</summary>
    public static byte[] SessionTerm(byte[] userToken)
    {
        using var term = new MemoryStream();
        term.WriteByte(131);
        term.WriteByte(116); // MAP_EXT
        WriteInt32(term, 1);
        WriteBinary(term, Encoding.ASCII.GetBytes("user_token"));
        WriteBinary(term, userToken);
        return term.ToArray();
    }

    /// <summary>A bare binary in External Term Format, as the signed remember-me cookie holds.</summary>
    public static byte[] BinaryTerm(byte[] value)
    {
        using var term = new MemoryStream();
        term.WriteByte(131);
        WriteBinary(term, value);
        return term.ToArray();
    }

    /// <summary>A compact RS512 JWS over <paramref name="headerJson"/> and <paramref name="payloadJson"/>.</summary>
    public static string SignRs512(RSA key, string headerJson, string payloadJson)
    {
        var input = $"{Base64Url(Encoding.UTF8.GetBytes(headerJson))}.{Base64Url(Encoding.UTF8.GetBytes(payloadJson))}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1);
        return $"{input}.{Base64Url(signature)}";
    }

    private static void WriteBinary(Stream term, byte[] value)
    {
        term.WriteByte(109); // BINARY_EXT
        WriteInt32(term, value.Length);
        term.Write(value);
    }

    private static void WriteInt32(Stream term, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        term.Write(buffer);
    }
}
