using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Base.Accounts;

/// <summary>
/// Web Push (decision 403, CODE-03): the VAPID identity of the server (RFC 8292, ES256) and the encryption of a message for the browser (RFC 8291, content coding aes128gcm of RFC 8188, one single record), made from the primitives of .NET
/// (<see cref="ECDsa"/>, <see cref="ECDiffieHellman"/>, <see cref="HKDF"/>, <see cref="AesGcm"/>) and nothing else. The push service of the browser sees only the encrypted content. Pure functions, checked against the test vectors of RFC 8291
/// appendix A (<c>WebPushTests</c>).
/// <para>
/// This is the ONE exception to "cryptography is never written by us" (CODE-03): the code is JulOS's own, tested Web Push code, taken over in substance unchanged (the owner's decision of 7 December 2026). It lives in this one file and nowhere else
/// in the base; a change to it is a change to the rule, and it must keep the vectors of the RFC as its test.
/// </para>
/// </summary>
public static class WebPush
{
    public const int MaxPayload = 3000;     // a push service takes at least 4096 bytes; 3000 leaves room for the header and the keys

    public static string B64(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Base64url (with or without padding); null when it is none.</summary>
    public static byte[]? FromB64(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 2048) return null;
        var s = text.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
    }

    /// <summary>A new key pair for VAPID: (the private part, 32 bytes; the public part, 65 bytes uncompressed).</summary>
    public static (byte[] Private, byte[] Public) NewVapidKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return (p.D!, Point(p.Q));
    }

    private static byte[] Point(ECPoint q)
    {
        var r = new byte[65];
        r[0] = 4;
        q.X!.CopyTo(r, 1 + 32 - q.X.Length);
        q.Y!.CopyTo(r, 33 + 32 - q.Y.Length);
        return r;
    }

    private static ECParameters Params(byte[] publicKey, byte[]? d = null)
    {
        var x = publicKey.AsSpan(1, 32).ToArray();
        var y = publicKey.AsSpan(33, 32).ToArray();
        return new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y }, D = d };
    }

    /// <summary>Whether this is a valid point on the curve P-256 (65 bytes, 0x04 first): the keys of a browser are checked like this before they are stored.</summary>
    public static bool IsPublicKey(byte[]? key)
    {
        if (key is not { Length: 65 } || key[0] != 4) return false;
        try { using var k = ECDiffieHellman.Create(Params(key)); return true; }
        catch (CryptographicException) { return false; }
    }

    /// <summary>
    /// The identity of the server towards the push service: a JWT (ES256) valid for that service (aud = the origin of the endpoint), at most 24 hours.
    /// Returns the value for the header Authorization ("vapid t=..., k=...").
    /// </summary>
    public static string VapidHeader(byte[] privateKey, byte[] publicKey, Uri endpoint, string subject, DateTimeOffset now)
    {
        var header = B64(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        var aud = endpoint.GetLeftPart(UriPartial.Authority);
        var claims = B64(Encoding.UTF8.GetBytes($"{{\"aud\":\"{Esc(aud)}\",\"exp\":{now.AddHours(12).ToUnixTimeSeconds()},\"sub\":\"{Esc(subject)}\"}}"));
        using var key = ECDsa.Create(Params(publicKey, privateKey));
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={header}.{claims}.{B64(signature)}, k={B64(publicKey)}";
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>
    /// Encrypts <paramref name="payload"/> for a subscription (RFC 8291): a fresh key pair per message and a fresh salt (both given only for tests).
    /// The result is the finished body of the request (the header with the salt, the record size and the key of the server, then the cipher text with its tag).
    /// </summary>
    public static byte[] Encrypt(byte[] payload, byte[] browserPublic, byte[] authSecret, byte[]? serverPrivate = null, byte[]? serverPublic = null, byte[]? salt = null)
    {
        if (payload.Length > MaxPayload) throw new ArgumentException("The message is too large.", nameof(payload));
        if (!IsPublicKey(browserPublic) || authSecret.Length != 16) throw new ArgumentException("The keys of the subscription are not valid.");
        using var server = serverPrivate is null ? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256) : ECDiffieHellman.Create(Params(serverPublic!, serverPrivate));
        var serverPub = serverPublic ?? Point(server.ExportParameters(false).Q);
        using var peer = ECDiffieHellman.Create(Params(browserPublic));
        var shared = server.DeriveRawSecretAgreement(peer.PublicKey);

        // RFC 8291, sections 3.3 and 3.4
        var prkKey = HKDF.Extract(HashAlgorithmName.SHA256, shared, authSecret);
        var keyInfo = Concat("WebPush: info\0"u8.ToArray(), browserPublic, serverPub);
        var ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, keyInfo);
        salt ??= RandomNumberGenerator.GetBytes(16);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, "Content-Encoding: nonce\0"u8.ToArray());

        var plain = new byte[payload.Length + 1];
        payload.CopyTo(plain, 0);
        plain[^1] = 2;                                  // the end of the one record, without further padding
        var body = new byte[16 + 4 + 1 + 65 + plain.Length + 16];
        salt.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16, 4), 4096);
        body[20] = 65;
        serverPub.CopyTo(body, 21);
        using var aes = new AesGcm(cek, 16);
        aes.Encrypt(nonce, plain, body.AsSpan(86, plain.Length), body.AsSpan(86 + plain.Length, 16));
        return body;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        var i = 0;
        foreach (var p in parts) { p.CopyTo(r.AsSpan(i)); i += p.Length; }
        return r;
    }
}
