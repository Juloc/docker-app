using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Base.Accounts;

/// <summary>The pure rules of passkeys (AUTH-17): limits, names, challenges, the user handle. The WebAuthn check itself is the library's, behind <see cref="IPasskeys"/>.</summary>
public static class PasskeyRules
{
    public const int MaxPerUser = 20, NameMax = 60, ChallengeBytes = 32;
    public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// So many open challenges of a sign-in there are at most, per address and in all (anybody may ask for them). When the limit is reached the new one pushes out the oldest (of that address, or of all) instead of being refused,
    /// so a flood cannot lock the others out of signing in.
    /// </summary>
    public const int MaxOpenLoginChallenges = 2000, MaxOpenLoginChallengesPerAddress = 10;

    /// <summary>The passkey doors per address: so many requests a minute (asking for options writes a row, so successes count too, unlike the lock after wrong tries).</summary>
    public const int RequestsPerMinute = 20;

    /// <summary>
    /// How a session began (<c>sessions.strength</c>): with password and code (also a recovery code, the hub, the setup), with a passkey, or with the password and a remembered device in place of the code (AUTH-18).
    /// </summary>
    public const string Password = "password", Passkey = "passkey", PasswordDevice = "password+device";

    /// <summary>What a challenge is for (<c>passkey_challenges.purpose</c>).</summary>
    public const string Register = "register", Login = "login";

    /// <summary>The user handle: the 16 bytes of the person's id. Nothing that gives the name away; it belongs to exactly one person and is checked against the owner of the credential id at every sign-in and confirmation.</summary>
    public static byte[] UserHandle(Guid userId) => userId.ToByteArray();

    public static bool HandleMatches(byte[]? handle, Guid userId) => handle is not null && CryptographicOperations.FixedTimeEquals(handle, UserHandle(userId));

    /// <summary>Only the hash of a challenge is stored: the table cannot be used to answer one.</summary>
    public static byte[] ChallengeHash(byte[] challenge) => SHA256.HashData(challenge);

    /// <summary>The name of a passkey: no control characters, blanks folded, 1 to 60 characters. Null: no good.</summary>
    public static string? CleanName(string? name)
    {
        if (name is null) return null;
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c);
        var clean = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is >= 1 and <= NameMax ? clean : null;
    }

    public static byte[]? FromBase64Url(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 8192) return null;
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(t); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// The challenge named in the <c>clientDataJSON</c> of a browser's answer, only to look up the stored hash. Nothing is believed here: the library compares the same challenge with the client data again and checks the origin and the kind.
    /// </summary>
    public static byte[]? ChallengeOf(string? clientDataBase64Url)
    {
        var raw = FromBase64Url(clientDataBase64Url);
        if (raw is null || raw.Length > 4096) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("challenge", out var c) && c.ValueKind == JsonValueKind.String
                ? FromBase64Url(c.GetString()) : null;
        }
        catch (JsonException) { return null; }
    }
}
