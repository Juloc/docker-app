using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Konscious.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace Base.Accounts;

/// <summary>
/// A password hash made by another system, kept until the person's first sign-in here (decision 757, AUTH-01). Only ASP.NET Core Identity's own format (version 3, the marker byte 0x01) is known; it is stored with the prefix
/// <see cref="AspNetIdentity"/> and the original Base64 behind it, and nothing is read as a legacy hash without that prefix. Checking it is the framework's job (<c>Microsoft.AspNetCore.Identity.PasswordHasher</c>), never our own code (CODE-03).
/// </summary>
public static class LegacyHashes
{
    public const string AspNetIdentity = "aspnet-identity-v3$";

    /// <summary>The most PBKDF2 iterations an imported hash may ask for (the framework's default is 100,000): a sign-in with it must not take seconds.</summary>
    public const int MaxIterations = 1_000_000;

    private static int ReadInt(byte[] b, int at) => (int)(((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3]);

    public static bool Is(string? stored) => stored is not null && stored.StartsWith(AspNetIdentity, StringComparison.Ordinal);

    /// <summary>The text to store for the original hash (the Base64 an ASP.NET Core Identity table holds), or null when it is not a version 3 hash of that kind.</summary>
    public static string? Store(string? original)
    {
        if (string.IsNullOrWhiteSpace(original) || original.Length > 400) return null;
        var bytes = new byte[300];
        if (!Convert.TryFromBase64String(original, bytes, out var n) || n is < 45 or > 200 || bytes[0] != 0x01) return null;
        // the version 3 header (big-endian): marker, PRF (1 = HMAC-SHA256, 2 = HMAC-SHA512; 0 = SHA-1 is refused), iteration count, salt length. A hash that asks for more work than a sign-in may cost, or for a weak PRF, is not taken.
        var prf = ReadInt(bytes, 1);
        var iterations = ReadInt(bytes, 5);
        var saltLength = ReadInt(bytes, 9);
        if (prf is not (1 or 2) || iterations is < 1 or > MaxIterations || saltLength is < 8 or > 64 || n - 13 - saltLength < 16) return null;
        return AspNetIdentity + original;
    }
}

/// <summary>
/// Password hash with Argon2id (64 MiB, 3 passes), from a library, never our own (CODE-03, AUTH-01). Stored as argon2id$m=65536,t=3,p=1$salt$hash (Base64).
/// The parameters stand in the hash, so they can be raised later; an older hash is rewritten at the next sign-in.
/// At most three computations run at once, so a burst of attempts cannot eat the memory.
/// </summary>
public sealed class PasswordHasher
{
    public const int MemoryKiB = 65536;
    public const int Iterations = 3;
    public const int Parallelism = 1;
    private const int KeyLength = 32;

    private static readonly SemaphoreSlim Gate = new(3);
    private readonly Lazy<Task<string>> _dummy;

    public PasswordHasher() => _dummy = new(() => HashAsync(Convert.ToHexString(RandomNumberGenerator.GetBytes(16))));

    /// <summary>A hash of a password nobody knows: checking against it takes as long as a real check, so an unknown user name answers no faster (AUTH-08).</summary>
    public Task<string> DummyHashAsync() => _dummy.Value;

    public async Task<string> HashAsync(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = await DeriveAsync(password, salt, MemoryKiB, Iterations, Parallelism, KeyLength);
        return $"argon2id$m={MemoryKiB},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public async Task<(bool Ok, bool NeedsRehash)> VerifyAsync(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "argon2id") return (false, false);
        var p = parts[1].Split(',').Select(x => x.Split('=')).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
        if (!int.TryParse(p.GetValueOrDefault("m"), out var m) || !int.TryParse(p.GetValueOrDefault("t"), out var t) || !int.TryParse(p.GetValueOrDefault("p"), out var par))
            return (false, false);
        // a stored value with absurd parameters must not turn a sign-in into minutes of work
        if (m is < 8 or > 4 * MemoryKiB || t is < 1 or > 10 || par is < 1 or > 8) return (false, false);
        byte[] salt, want;
        try { salt = Convert.FromBase64String(parts[2]); want = Convert.FromBase64String(parts[3]); }
        catch (FormatException) { return (false, false); }
        if (want.Length is < 16 or > 64) return (false, false);
        var got = await DeriveAsync(password, salt, m, t, par, want.Length);
        var ok = CryptographicOperations.FixedTimeEquals(got, want);
        return (ok, ok && (m < MemoryKiB || t < Iterations || par < Parallelism));
    }

    /// <summary>
    /// Checks a password against a hash with the prefix <see cref="LegacyHashes.AspNetIdentity"/> (anything else is false). A right password is always "needs rehash": the caller writes an Argon2id hash of it at once. A wrong one costs an Argon2id check on top,
    /// so it takes as long as any wrong password.
    /// </summary>
    public async Task<(bool Ok, bool NeedsRehash)> VerifyLegacyAsync(string password, string stored)
    {
        if (!LegacyHashes.Is(stored)) return (false, false);
        var original = stored[LegacyHashes.AspNetIdentity.Length..];
        bool ok;
        await Gate.WaitAsync();
        try
        {
            ok = await Task.Run(() =>
            {
                try { return Framework.VerifyHashedPassword(new LegacyPerson(), original, password) != PasswordVerificationResult.Failed; }
                catch (FormatException) { return false; }
            });
        }
        finally { Gate.Release(); }
        if (ok) return (true, true);
        await VerifyAsync(password, await DummyHashAsync());
        return (false, false);
    }

    private sealed class LegacyPerson;

    private static readonly PasswordHasher<LegacyPerson> Framework = new();

    private static async Task<byte[]> DeriveAsync(string password, byte[] salt, int memoryKiB, int iterations, int parallelism, int length)
    {
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                using var argon = new Argon2id(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC)))
                {
                    Salt = salt, MemorySize = memoryKiB, Iterations = iterations, DegreeOfParallelism = parallelism,
                };
                return argon.GetBytes(length);
            });
        }
        finally
        {
            // the 64 MiB of the computation are garbage now; with no other computation running, give them back at once: an idle app makes no new
            // garbage, so without this the next collection (and the memory) would wait for the next burst of work (measured on caddy: +63 MB after one sign-in, kept)
            if (Gate.Release() == 2) GiveBack();
        }
    }

    // 0.4.7: in the aggressive mode, which also decommits the freed regions, and with malloc_trim (Memory.GiveBack); a forced collection alone kept them
    private static void GiveBack() => Memory.GiveBack();
}
