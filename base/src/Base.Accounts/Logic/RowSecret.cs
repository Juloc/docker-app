using System.Security.Cryptography;
using System.Text;

namespace Base.Accounts;

/// <summary>
/// A secret of an app's own table (a token, a key, a password for a mailbox) sealed so that it opens only in the row it was made for (decision 582). A thin layer over <see cref="SecretBox"/> and nothing else: the box already binds a value to a 16-byte owner
/// id; this derives that id from the table's name and the row's id (the SHA-256 of both, cut to 16 bytes, the way <see cref="OutsideStore.Owner"/> does it), so a value copied into another row or another table does not open, and a value whose text was changed does not open
/// either. The stored text is Base64 of the box's bytes, one text column. <c>RowSecret</c> adds no cryptography; the apps no longer each write the derivation and the Base64 round trip.
/// <para>
/// <c>Open</c> never throws for a value that is wrong, foreign or damaged: it answers null, so a lost secret fails the one thing that needs it and never the page or the server. The row's id must be the row's primary key and must never change: a secret stays
/// with its row until the row goes. To bind a value to more than one thing (a column too), name it in <c>table</c>: <c>"mail_accounts.password"</c>.
/// </para>
/// </summary>
public sealed class RowSecret(SecretBox box)
{
    /// <summary>The text to store in the column: the sealed value, bound to this table and this row.</summary>
    public string Seal(string table, Guid rowId, string plain)
    {
        ArgumentNullException.ThrowIfNull(plain);
        return box.SealText(plain, OwnerOf(table, rowId));
    }

    /// <summary>The secret, or null when it cannot be opened here: sealed for another table or row, another key, damaged, cut, or not a sealed value at all.</summary>
    public string? Open(string table, Guid rowId, string? sealedText)
    {
        var owner = OwnerOf(table, rowId);                      // a table that is not named is a fault of the caller, also for a value that is not there
        return box.OpenText(sealedText, owner);
    }

    /// <summary>The id the box binds the value to. The row id comes last and has a fixed length, so no table name can make two different pairs one text.</summary>
    internal static Guid OwnerOf(string table, Guid rowId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        return new(SHA256.HashData(Encoding.UTF8.GetBytes($"row-secret:{table}:{rowId:D}"))[..16]);
    }
}
