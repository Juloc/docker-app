using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Base.Core;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>The caps of a ZIP beside those of <see cref="UploadLimits"/> (files, depth, path length, bytes in all), and what the app wants of the names.</summary>
/// <param name="MaxFileBytes">The size of one unpacked file.</param>
/// <param name="MaxRatio">Unpacked bytes in all for each byte of the ZIP; counted once more than 1 MiB has come out.</param>
/// <param name="StripTopFolder">When every file lies in one top folder, that folder is taken off.</param>
/// <param name="Allow">The app's rule for a path (after the top folder is taken off); a path it refuses refuses the ZIP. Null allows all.</param>
public sealed record ZipOptions(long MaxFileBytes = 10L * 1024 * 1024, int MaxRatio = 100, bool StripTopFolder = true, Func<string, bool>? Allow = null);

/// <summary>One file of a ZIP: its checked path, its length as counted when it was unpacked (never the archive's claim) and its bytes.</summary>
public sealed class ZipFileEntry
{
    private readonly ZipArchiveEntry _entry;

    internal ZipFileEntry(ZipArchiveEntry entry, string path) { _entry = entry; Path = path; }

    public string Path { get; internal set; }
    public long Length { get; internal set; }
    internal (long Length, uint Crc) Claimed => (_entry.Length, _entry.Crc32);

    /// <summary>The bytes, unpacked while they are read. Read one file after another and close each: the files share the one stream of the ZIP.</summary>
    public Stream Open() => _entry.Open();
}

/// <summary>
/// The files of one uploaded ZIP with their folder paths, for what <see cref="UploadPaths"/> gives for a chosen folder (SEC-04). It lies beside it in Base.Ui because it uses the same path check and limits and reads the
/// same <c>IFormFile</c>. <see cref="OpenAsync"/> first checks every name and then unpacks every file once into nothing, counting the bytes that really come out, so a refused ZIP gives an error before the app has
/// written a file; the archive is never held in memory and nothing is written to disk. Refused: a path <see cref="UploadPaths.TryClean"/> refuses (<c>upload.path</c>), more files (<c>upload.too_many</c>) or bytes in
/// all (<c>upload.too_large</c>) than the limits, two files with one path, also when only the case differs (<c>upload.double</c>), a larger file (<c>zip.file_too_large</c>), a higher ratio (<c>zip.ratio</c>), a link
/// (<c>zip.link</c>), an encrypted file (<c>zip.encrypted</c>) and what is no readable ZIP or says wrong sizes (<c>zip.broken</c>). Folders, <c>__MACOSX/</c>, <c>.DS_Store</c> and <c>Thumbs.db</c> are left out.
/// An error that is about one file has its name in <c>Error.Fields["zip_entry"]</c>. A ZIP inside the ZIP is just a file. ZIP64 (over 4 GB or 65,534 entries) is not read.
/// </summary>
public sealed class ZipFiles : IDisposable
{
    private const int EndRecord = 22, RatioFrom = 1024 * 1024;
    private readonly ZipArchive _archive;

    private ZipFiles(ZipArchive archive, IReadOnlyList<ZipFileEntry> files) { _archive = archive; Files = files; }

    /// <summary>The files in the order of the archive.</summary>
    public IReadOnlyList<ZipFileEntry> Files { get; }

    public void Dispose() => _archive.Dispose();

    /// <summary>The ZIP of a post: the one file of the field <paramref name="field"/> when it is a single plain <c>.zip</c> (not a file inside a chosen folder), else null (read the post with <see cref="UploadPaths.Read"/>).</summary>
    public static IFormFile? In(IFormFileCollection files, string field)
    {
        IFormFile? one = null;
        foreach (var file in files)
        {
            if (file.Name != field || (file.Length == 0 && string.IsNullOrEmpty(file.FileName))) continue;
            if (one is not null) return null;
            one = file;
        }
        return one is not null && one.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !one.FileName.Contains('/') ? one : null;
    }

    /// <summary>
    /// Opens and checks a ZIP. <paramref name="zip"/> must be seekable (an upload's <c>OpenReadStream()</c>, a temp file); it is closed with the result, and at once when the ZIP is refused.
    /// <paramref name="limits"/> are those the app gives <see cref="UploadPaths.Read"/>.
    /// </summary>
    public static async Task<Result<ZipFiles>> OpenAsync(Stream zip, UploadLimits? limits = null, ZipOptions? options = null, CancellationToken ct = default)
    {
        if (!zip.CanSeek) throw new ArgumentException("The ZIP must be seekable: a temp file or an upload's stream.", nameof(zip));
        limits ??= new UploadLimits();
        options ??= new ZipOptions();
        ZipArchive? archive = null;
        var keep = false;
        try
        {
            if (CheckDirectory(zip, limits.MaxFiles) is { } refused) return refused;
            zip.Position = 0;
            archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: false, new NameEncoding());
            var files = new List<ZipFileEntry>();
            if (Check(archive, limits, options, files) is { } bad) return bad;
            if (await Unpack(files, zip.Length, limits, options, ct) is { } wrong) return wrong;
            keep = true;
            return new ZipFiles(archive, files);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or NotSupportedException)
        {
            return Broken();
        }
        finally
        {
            if (!keep) { archive?.Dispose(); await zip.DisposeAsync(); }
        }
    }

    // the archive's list is read into memory as a whole, so its size is bounded before it is read: it ends where the end record begins, and every entry takes at least 46 bytes of it
    private static Error? CheckDirectory(Stream zip, int maxFiles)
    {
        var length = zip.Length;
        if (length < EndRecord) return Broken();
        var tail = new byte[(int)Math.Min(length, EndRecord + ushort.MaxValue)];
        zip.Position = length - tail.Length;
        zip.ReadExactly(tail);
        for (var i = tail.Length - EndRecord; i >= 0; i--)
        {
            var end = tail.AsSpan(i, EndRecord);
            if (!end.StartsWith("PK\u0005\u0006"u8)) continue;
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
            // a ZIP64 mark would send the reader to another list than the one measured here
            if (BinaryPrimitives.ReadUInt16LittleEndian(end[4..]) == ushort.MaxValue || BinaryPrimitives.ReadUInt16LittleEndian(end[10..]) == ushort.MaxValue || offset == uint.MaxValue) return Broken();
            var size = length - tail.Length + i - offset;
            if (size < 0) return Broken();
            return size > maxFiles * 512L + 65536 ? TooMany() : null;
        }
        return Broken();
    }

    private static Error? Check(ZipArchive archive, UploadLimits limits, ZipOptions options, List<ZipFileEntry> files)
    {
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (name.EndsWith('/') || Left(name)) continue;
            if (files.Count >= limits.MaxFiles) return TooMany();
            if (entry.IsEncrypted) return About("zip.encrypted", "An encrypted file cannot be read", name);
            var type = (entry.ExternalAttributes >> 16) & 0xF000;   // the Unix mode of the maker: none, or a plain file
            if (type is not (0 or 0x8000)) return About("zip.link", "A link or a special file is not taken", name);
            if (!UploadPaths.TryClean(name, limits, out var path)) return BadPath(name);
            files.Add(new ZipFileEntry(entry, path));
        }

        if (options.StripTopFolder && files.Count > 0 && files[0].Path.IndexOf('/') is var slash and > 0)
        {
            var top = files[0].Path[..(slash + 1)];
            if (files.TrueForAll(f => f.Path.StartsWith(top, StringComparison.Ordinal)))
                foreach (var file in files) file.Path = file.Path[top.Length..];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (options.Allow is { } allow && !allow(file.Path)) return BadPath(file.Path);
            if (!seen.Add(file.Path)) return Twice(file.Path);
        }
        // a file cannot be a folder too
        foreach (var file in files)
            for (var at = file.Path.IndexOf('/'); at > 0; at = file.Path.IndexOf('/', at + 1))
                if (seen.Contains(file.Path[..at])) return Twice(file.Path[..at]);
        return null;
    }

    // unpacks every file into nothing: the sizes are what comes out, and the first limit stops it
    private static async Task<Error?> Unpack(List<ZipFileEntry> files, long packed, UploadLimits limits, ZipOptions options, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long total = 0;
            foreach (var file in files)
            {
                long length = 0;
                var crc = uint.MaxValue;
                var claimed = file.Claimed;
                await using var stream = file.Open();
                for (int read; (read = await stream.ReadAsync(buffer, ct)) > 0;)
                {
                    length += read;
                    total += read;
                    if (length > options.MaxFileBytes) return About("zip.file_too_large", "A file is too large", file.Path);
                    if (total > limits.MaxTotalBytes) return Error.Invalid("upload.too_large", "The files are too large in all.");
                    if (total > RatioFrom && total / options.MaxRatio > packed) return About("zip.ratio", "The ZIP unpacks to far more than its size", file.Path);
                    crc = Crc(crc, buffer.AsSpan(0, read));
                }
                // a reader stops at the claimed size, so a wrong claim shows as cut or changed content
                if (length != claimed.Length || ~crc != claimed.Crc) return About("zip.broken", "The ZIP says wrong things about a file", file.Path);
                file.Length = length;
            }
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static readonly uint[] CrcTable = CrcRows();

    private static uint[] CrcRows()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    // the checksum of the ZIP format (against damage, not against anybody)
    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
        return crc;
    }

    private static bool Left(string name)
    {
        var file = name[(name.LastIndexOf('/') + 1)..];
        return name.StartsWith("__MACOSX/", StringComparison.Ordinal) || file == ".DS_Store" || file.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase);
    }

    private static Error Broken() => Error.Invalid("zip.broken", "This is not a ZIP file that can be read.");
    private static Error TooMany() => Error.Invalid("upload.too_many", "Too many files.");
    private static Error BadPath(string name) => About("upload.path", "A file has a path that is not allowed", name);
    private static Error Twice(string name) => About("upload.double", "Two files have the same path", name);

    // the name is the uploader's: cut, and no control characters, for a log or a page
    private static Error About(string code, string message, string name)
    {
        var shown = string.Create(Math.Min(name.Length, 200), name, static (to, source) => { for (var i = 0; i < to.Length; i++) to[i] = char.IsControl(source[i]) ? '?' : source[i]; });
        return new Error(ErrorKind.Invalid, code, $"{message}: {shown}", new Dictionary<string, string> { ["zip_entry"] = shown });
    }

    // a name without the UTF-8 mark: UTF-8 when it is that (macOS), else the code page of a western Windows (CP850)
    private sealed class NameEncoding : Encoding
    {
        private static readonly UTF8Encoding Strict = new(false, true);
        private static readonly Encoding Dos = CodePagesEncodingProvider.Instance.GetEncoding(850)!;

        private static string Decode(ReadOnlySpan<byte> bytes)
        {
            try { return Strict.GetString(bytes); }
            catch (DecoderFallbackException) { return Dos.GetString(bytes); }
        }

        public override int GetCharCount(byte[] bytes, int index, int count) => Decode(bytes.AsSpan(index, count)).Length;

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            var text = Decode(bytes.AsSpan(byteIndex, byteCount));
            text.CopyTo(0, chars, charIndex, text.Length);
            return text.Length;
        }

        public override int GetByteCount(char[] chars, int index, int count) => UTF8.GetByteCount(chars, index, count);
        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => UTF8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);
        public override int GetMaxByteCount(int charCount) => UTF8.GetMaxByteCount(charCount);
        public override int GetMaxCharCount(int byteCount) => byteCount;
    }
}
