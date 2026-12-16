using System.Security.Cryptography;
using System.Text;

namespace Base.Accounts;

/// <summary>
/// The one-time code of the first setup. It is written to the server log only, so only somebody with access to the server can create
/// the first account (AUTH-09). A fixed value can be given for tests; otherwise it is random (12 characters, 60 bit) and new at every start.
/// </summary>
public sealed class SetupCode(string? fixedValue = null)
{
    private int _used;

    public string Value { get; } = string.IsNullOrWhiteSpace(fixedValue) ? Generate() : fixedValue.Trim();

    private static string Generate()
    {
        var raw = Base32.Encode(RandomNumberGenerator.GetBytes(8))[..12];
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
    }

    public bool Matches(string? input)
    {
        if (IsUsed || input is null || input.Length > 64) return false;
        var a = Encoding.UTF8.GetBytes(Normalize(input));
        var b = Encoding.UTF8.GetBytes(Normalize(Value));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    public bool IsUsed => Volatile.Read(ref _used) != 0;

    public void MarkUsed() => Volatile.Write(ref _used, 1);

    /// <summary>Uses the code up, once: true for the one caller that got it, false for every other, also at the same moment. The first account takes it inside its transaction (under the lock of the first account) and gives it back with <see cref="Release"/> when the account was not made after all.</summary>
    internal bool TryTake() => Interlocked.CompareExchange(ref _used, 1, 0) == 0;

    internal void Release() => Volatile.Write(ref _used, 0);

    private static string Normalize(string s) => new(s.Where(c => c is not ('-' or ' ')).Select(char.ToUpperInvariant).ToArray());
}
