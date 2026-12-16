using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Base.Accounts;

/// <summary>A fault of an aes128gcm stream: <see cref="Corrupt"/> (a tag did not check, wrong key, a record in the wrong place, no valid delimiter, data after the last record), <see cref="Truncated"/> (the last record is missing), <see cref="Format"/> (a header this reader refuses).</summary>
public sealed class Rfc8188Exception(string kind, string message) : Exception(message)
{
    public const string Corrupt = "corrupt";
    public const string Truncated = "truncated";
    public const string Format = "format";

    public string Kind { get; } = kind;
}

/// <summary>
/// The content coding aes128gcm of RFC 8188 (Encrypted Content-Encoding for HTTP), from .NET's <see cref="HKDF"/> and <see cref="AesGcm"/> and nothing else (CODE-03); the ONE implementation in the base (Web Push, RFC 8291, and the encrypted
/// backup file, <c>EncryptedStream</c>, both sit on it). Header: salt (16), record size rs (4, big-endian), idlen (1), keyid. PRK = HKDF-Extract(salt, IKM); CEK = 16 bytes and NONCE = 12 bytes, expanded with
/// "Content-Encoding: aes128gcm\0" and "Content-Encoding: nonce\0"; the nonce of record n is NONCE xor n (big-endian). A record is cipher text of (data, delimiter, zero padding) plus a 16-byte tag, rs bytes long except the last;
/// the delimiter is 0x01 in every record but the last and 0x02 in the last. The reader refuses a stream whose last record lacks 0x02 (truncation) or that goes on after it, and hands out a record's data only after its tag checked.
/// Checked against the test vectors of RFC 8188 sections 3.1 and 3.2 (<c>Rfc8188Tests</c>) and of RFC 8291 appendix A (<c>WebPushTests</c>). At most 2^32-1 records.
/// </summary>
public static class Rfc8188
{
    public const int SaltSize = 16, TagSize = 16, MinRecordSize = 18;
    private static readonly byte[] CekInfo = "Content-Encoding: aes128gcm\0"u8.ToArray();
    private static readonly byte[] NonceInfo = "Content-Encoding: nonce\0"u8.ToArray();

    private sealed class Keys : IDisposable
    {
        public readonly byte[] Cek = new byte[16];
        public readonly byte[] Nonce = new byte[12];
        public readonly AesGcm Aes;

        public Keys(ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt)
        {
            var prk = new byte[32];
            HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt, prk);
            HKDF.Expand(HashAlgorithmName.SHA256, prk, Cek, CekInfo);
            HKDF.Expand(HashAlgorithmName.SHA256, prk, Nonce, NonceInfo);
            CryptographicOperations.ZeroMemory(prk);
            Aes = new AesGcm(Cek, TagSize);
        }

        public void RecordNonce(Span<byte> nonce, uint seq)
        {
            Nonce.CopyTo(nonce);
            var s = (uint)BinaryPrimitives.ReadUInt32BigEndian(nonce[8..]) ^ seq;
            BinaryPrimitives.WriteUInt32BigEndian(nonce[8..], s);
        }

        public void Dispose()
        {
            Aes.Dispose();
            CryptographicOperations.ZeroMemory(Cek);
            CryptographicOperations.ZeroMemory(Nonce);
        }
    }

    private static byte[] Header(ReadOnlySpan<byte> salt, uint rs, ReadOnlySpan<byte> keyId)
    {
        if (salt.Length != SaltSize) throw new ArgumentException("The salt is 16 bytes.", nameof(salt));
        if (keyId.Length > 255) throw new ArgumentException("The key id is at most 255 bytes.", nameof(keyId));
        if (rs < MinRecordSize) throw new ArgumentException("The record size is at least 18.", nameof(rs));
        var h = new byte[SaltSize + 4 + 1 + keyId.Length];
        salt.CopyTo(h);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(SaltSize), rs);
        h[SaltSize + 4] = (byte)keyId.Length;
        keyId.CopyTo(h.AsSpan(SaltSize + 5));
        return h;
    }

    /// <summary>One record: data, the delimiter, <paramref name="padding"/> zero bytes, the tag. Returns its length.</summary>
    private static int Seal(Keys k, uint seq, ReadOnlySpan<byte> data, bool last, int padding, byte[] scratch, Span<byte> dest)
    {
        var plainLength = data.Length + 1 + padding;
        data.CopyTo(scratch);
        scratch[data.Length] = last ? (byte)2 : (byte)1;
        scratch.AsSpan(data.Length + 1, padding).Clear();
        var nonce = new byte[12];
        k.RecordNonce(nonce, seq);
        k.Aes.Encrypt(nonce, scratch.AsSpan(0, plainLength), dest[..plainLength], dest.Slice(plainLength, TagSize));
        return plainLength + TagSize;
    }

    /// <summary>For tests: a stream whose records are exactly the given plain texts (data, delimiter, padding as the test wants them), properly sealed, record i with number i.</summary>
    internal static byte[] Build(ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt, uint rs, params byte[][] plainRecords)
    {
        var header = Header(salt, rs, []);
        using var k = new Keys(ikm, salt);
        var output = new List<byte>(header);
        for (var i = 0; i < plainRecords.Length; i++)
        {
            var plain = plainRecords[i];
            var cipher = new byte[plain.Length + TagSize];
            var nonce = new byte[12];
            k.RecordNonce(nonce, (uint)i);
            k.Aes.Encrypt(nonce, plain, cipher.AsSpan(0, plain.Length), cipher.AsSpan(plain.Length, TagSize));
            output.AddRange(cipher);
        }
        return [.. output];
    }

    /// <summary>The whole stream in memory (Web Push: one small record). <paramref name="padding"/> is for tests (the vector of RFC 8188 section 3.2).</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt, uint rs, ReadOnlySpan<byte> keyId, ReadOnlySpan<byte> payload, int padding = 0)
    {
        var header = Header(salt, rs, keyId);
        var room = (int)rs - TagSize - 1;
        if (padding < 0 || padding >= room) throw new ArgumentOutOfRangeException(nameof(padding));
        var records = payload.Length <= room ? 1 : 1 + (payload.Length - room + (room - padding) - 1) / (room - padding);
        var output = new byte[header.Length + payload.Length + records * (1 + TagSize) + (records - 1) * padding];
        header.CopyTo(output, 0);
        var at = header.Length;
        using var k = new Keys(ikm, salt);
        var scratch = new byte[rs];
        for (uint seq = 0; ; seq++)
        {
            var last = payload.Length <= room;
            var take = last ? payload.Length : room - padding;
            at += Seal(k, seq, payload[..take], last, last ? 0 : padding, scratch, output.AsSpan(at));
            payload = payload[take..];
            if (last) break;
        }
        return output;
    }

    /// <summary>Streams <paramref name="plain"/> as records of <paramref name="rs"/> bytes. Reads one byte ahead to know the last record, so a length that is a multiple of the data size does not end with an empty record. <paramref name="firstRecord"/> is for tests (the limit of records).</summary>
    public static async Task EncryptAsync(Stream plain, Stream output, ReadOnlyMemory<byte> ikm, ReadOnlyMemory<byte> salt, uint rs, ReadOnlyMemory<byte> keyId, CancellationToken ct, int padding = 0, uint firstRecord = 0)
    {
        var header = Header(salt.Span, rs, keyId.Span);
        var room = (int)rs - TagSize - 1;
        if (padding < 0 || padding >= room) throw new ArgumentOutOfRangeException(nameof(padding));
        var buffer = new byte[room + 1];
        var scratch = new byte[rs];
        var sealedRecord = new byte[rs];
        using var k = new Keys(ikm.Span, salt.Span);
        try
        {
            await output.WriteAsync(header, ct);
            var have = 0;
            for (var seq = (long)firstRecord; ; seq++)
            {
                if (seq >= uint.MaxValue) throw new InvalidOperationException("The stream has more than 2^32-1 records.");
                have += await plain.ReadAtLeastAsync(buffer.AsMemory(have, buffer.Length - have), buffer.Length - have, throwOnEndOfStream: false, ct);
                var last = have <= room;
                var take = last ? have : room - padding;
                var n = Seal(k, (uint)seq, buffer.AsSpan(0, take), last, last ? 0 : padding, scratch, sealedRecord);
                await output.WriteAsync(sealedRecord.AsMemory(0, n), ct);
                if (last) break;
                buffer.AsSpan(take, have - take).CopyTo(buffer);
                have -= take;
            }
            await output.FlushAsync(ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            CryptographicOperations.ZeroMemory(scratch);
        }
    }

    /// <summary>Reads the whole stream; <paramref name="maxRecordSize"/> keeps a hostile header from asking for a huge buffer. Faults are <see cref="Rfc8188Exception"/>.</summary>
    public static async Task DecryptAsync(Stream encrypted, Stream plain, ReadOnlyMemory<byte> ikm, uint maxRecordSize, CancellationToken ct)
    {
        var fixedPart = new byte[SaltSize + 5];
        if (await encrypted.ReadAtLeastAsync(fixedPart, fixedPart.Length, throwOnEndOfStream: false, ct) < fixedPart.Length)
            throw new Rfc8188Exception(Rfc8188Exception.Truncated, "The stream ends inside its header.");
        var rs = BinaryPrimitives.ReadUInt32BigEndian(fixedPart.AsSpan(SaltSize));
        if (rs < MinRecordSize || rs > maxRecordSize) throw new Rfc8188Exception(Rfc8188Exception.Format, "A record size this reader does not take.");
        var keyId = new byte[fixedPart[SaltSize + 4]];
        if (await encrypted.ReadAtLeastAsync(keyId, keyId.Length, throwOnEndOfStream: false, ct) < keyId.Length)
            throw new Rfc8188Exception(Rfc8188Exception.Truncated, "The stream ends inside its header.");

        var buffer = new byte[rs];
        var data = new byte[rs - TagSize];
        var peek = new byte[1];
        using var k = new Keys(ikm.Span, fixedPart.AsSpan(0, SaltSize));
        try
        {
            var nonce = new byte[12];
            for (long seq = 0; ; seq++)
            {
                if (seq >= uint.MaxValue) throw new Rfc8188Exception(Rfc8188Exception.Corrupt, "Too many records.");
                var n = await encrypted.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
                if (n <= TagSize) throw new Rfc8188Exception(Rfc8188Exception.Truncated, "The stream ends before its last record.");
                var length = n - TagSize;
                k.RecordNonce(nonce, (uint)seq);
                try { k.Aes.Decrypt(nonce, buffer.AsSpan(0, length), buffer.AsSpan(length, TagSize), data.AsSpan(0, length)); }
                catch (CryptographicException) { throw new Rfc8188Exception(Rfc8188Exception.Corrupt, "A record does not check: the data was changed or reordered, or the key is wrong."); }
                var i = length - 1;
                while (i >= 0 && data[i] == 0) i--;
                if (i < 0 || data[i] > 2) throw new Rfc8188Exception(Rfc8188Exception.Corrupt, "A record has no valid delimiter.");
                if (data[i] == 2)
                {
                    if (n == buffer.Length && await encrypted.ReadAsync(peek, ct) > 0) throw new Rfc8188Exception(Rfc8188Exception.Corrupt, "Data after the last record.");
                    await plain.WriteAsync(data.AsMemory(0, i), ct);
                    return;
                }
                if (n < buffer.Length) throw new Rfc8188Exception(Rfc8188Exception.Truncated, "The last record is missing.");
                await plain.WriteAsync(data.AsMemory(0, i), ct);
            }
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}
