using System.Text;

namespace Base.Ui;

/// <summary>
/// A QR code made on the server: a port of <c>qr.js</c> of 0.x (ISO/IEC 18004, byte mode UTF-8, error correction M, versions 1 to 10, up to 213 bytes: enough for the
/// authenticator address). A QR code is a picture format, not cryptography, so writing it ourselves does not touch CODE-03. The port is the same steps in the same order
/// as the script, so that the two give the same modules; a test compares them with fixtures made by running the script itself in a browser (TEST-01: never a port
/// tested against itself).
/// </summary>
public static class Qr
{
    private const int Versions = 10;
    // error correction M: correction words per block and number of blocks, index = version
    private static readonly int[] EccPerBlock = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] Blocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];
    private const int FormatM = 0;   // the two format bits of level M

    // ---- Reed-Solomon over GF(256), polynomial 0x11D ----
    private static readonly byte[] Exp = new byte[512];
    private static readonly byte[] Log = new byte[256];

    static Qr()
    {
        for (int i = 0, x = 1; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11d;
        }
        for (var i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    private static int Mul(int a, int b) => a != 0 && b != 0 ? Exp[Log[a] + Log[b]] : 0;

    /// <summary>The remainder of data * x^n divided by the generator polynomial of degree n: the correction words.</summary>
    private static int[] ReedSolomon(int[] data, int n)
    {
        var gen = new[] { 1 };
        for (var i = 0; i < n; i++)
        {
            var next = new int[gen.Length + 1];
            for (var j = 0; j < gen.Length; j++)
            {
                next[j] ^= gen[j];
                next[j + 1] ^= Mul(gen[j], Exp[i]);
            }
            gen = next;
        }
        var rem = new int[n];
        foreach (var b in data)
        {
            var f = b ^ rem[0];
            Array.Copy(rem, 1, rem, 0, n - 1);
            rem[n - 1] = 0;
            if (f != 0) for (var i = 0; i < n; i++) rem[i] ^= Mul(gen[i + 1], f);
        }
        return rem;
    }

    // ---- Sizes ----
    private static int SizeOf(int v) => 17 + 4 * v;

    private static int RawCodewords(int v)
    {
        var bits = (16 * v + 128) * v + 64;
        if (v >= 2) { var a = v / 7 + 2; bits -= (25 * a - 10) * a - 55; }
        if (v >= 7) bits -= 36;
        return bits >> 3;
    }

    private static int DataCodewords(int v) => RawCodewords(v) - EccPerBlock[v] * Blocks[v];
    private static int LengthBits(int v) => v < 10 ? 8 : 16;

    /// <summary>The smallest version the text fits into; 0 when it is too long.</summary>
    private static int PickVersion(int len)
    {
        for (var v = 1; v <= Versions; v++) if (4 + LengthBits(v) + len * 8 <= DataCodewords(v) * 8) return v;
        return 0;
    }

    // ---- Data bits, blocks, interleaving ----
    private static int[] CodewordsFor(byte[] bytes, int v)
    {
        var bits = new List<int>();
        void Put(int value, int count) { for (var i = count - 1; i >= 0; i--) bits.Add((value >> i) & 1); }
        Put(0b0100, 4);
        Put(bytes.Length, LengthBits(v));
        foreach (var b in bytes) Put(b, 8);
        var cap = DataCodewords(v) * 8;
        Put(0, Math.Min(4, cap - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(0);
        var data = new List<int>();
        for (var i = 0; i < bits.Count; i += 8)
        {
            var value = 0;
            for (var k = 0; k < 8; k++) value = (value << 1) | bits[i + k];
            data.Add(value);
        }
        for (var pad = 0xec; data.Count < DataCodewords(v); pad ^= 0xec ^ 0x11) data.Add(pad);

        int nb = Blocks[v], eccLen = EccPerBlock[v], raw = RawCodewords(v);
        int shortLen = raw / nb, nShort = nb - raw % nb;
        var blocks = new List<(int[] Data, int[] Ecc)>();
        var at = 0;
        for (var i = 0; i < nb; i++)
        {
            var dlen = shortLen - eccLen + (i < nShort ? 0 : 1);
            var part = data.GetRange(at, dlen).ToArray();
            at += dlen;
            blocks.Add((part, ReedSolomon(part, eccLen)));
        }
        var result = new List<int>();
        for (var i = 0; i <= shortLen - eccLen; i++) foreach (var b in blocks) if (i < b.Data.Length) result.Add(b.Data[i]);
        for (var i = 0; i < eccLen; i++) foreach (var b in blocks) result.Add(b.Ecc[i]);
        return [.. result];
    }

    // ---- Matrix ----
    private static int[] AlignmentPositions(int v)
    {
        if (v == 1) return [];
        int n = v / 7 + 2, size = SizeOf(v);
        var numerator = v * 4 + 4;
        var step = (numerator + (n * 2 - 2) - 1) / (n * 2 - 2) * 2;   // ceil(numerator / (2n - 2)) * 2
        var r = new List<int> { 6 };
        for (var p = size - 7; r.Count < n; p -= step) r.Insert(1, p);
        return [.. r];
    }

    private static bool Bit(int x, int i) => ((x >> i) & 1) != 0;

    private static bool[][] Build(int v, int[] codewords)
    {
        var size = SizeOf(v);
        var mod = new bool[size][];
        var fn = new bool[size][];
        for (var i = 0; i < size; i++) { mod[i] = new bool[size]; fn[i] = new bool[size]; }
        void Set(int x, int y, bool dark) { mod[y][x] = dark; fn[y][x] = true; }

        for (var i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        void Finder(int cx, int cy)
        {
            for (var dy = -4; dy <= 4; dy++)
                for (var dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), x = cx + dx, y = cy + dy;
                    if (x >= 0 && x < size && y >= 0 && y < size) Set(x, y, d != 2 && d != 4);
                }
        }
        Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
        var al = AlignmentPositions(v);
        for (var i = 0; i < al.Length; i++)
            for (var j = 0; j < al.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == al.Length - 1) || (i == al.Length - 1 && j == 0)) continue;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++) Set(al[i] + dx, al[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        void FormatBits(int mask)
        {
            var data = (FormatM << 3) | mask;
            var rem = data;
            for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            var bits = ((data << 10) | rem) ^ 0x5412;
            for (var i = 0; i <= 5; i++) Set(8, i, Bit(bits, i));
            Set(8, 7, Bit(bits, 6)); Set(8, 8, Bit(bits, 7)); Set(7, 8, Bit(bits, 8));
            for (var i = 9; i < 15; i++) Set(14 - i, 8, Bit(bits, i));
            for (var i = 0; i < 8; i++) Set(size - 1 - i, 8, Bit(bits, i));
            for (var i = 8; i < 15; i++) Set(8, size - 15 + i, Bit(bits, i));
            Set(8, size - 8, true);
        }
        FormatBits(0);   // reserve the place so the data leaves it out; the real bits follow once the mask is chosen
        if (v >= 7)
        {
            var rem = v;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1f25);
            var bits = (v << 12) | rem;
            for (var i = 0; i < 18; i++) { var a = size - 11 + i % 3; var b = i / 3; Set(a, b, Bit(bits, i)); Set(b, a, Bit(bits, i)); }
        }

        // data in a zigzag from the bottom right, two columns wide
        var k = 0;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < size; vert++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var y = ((right + 1) & 2) == 0 ? size - 1 - vert : vert;
                    if (!fn[y][x] && k < codewords.Length * 8) { mod[y][x] = Bit(codewords[k >> 3], 7 - (k & 7)); k++; }
                }
        }

        // choose the mask: the one with the smallest penalty
        void Apply(int m)
        {
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    if (!fn[y][x] && Masked(m, x, y)) mod[y][x] = !mod[y][x];
        }
        int best = 0, bestScore = int.MaxValue;
        for (var m = 0; m < 8; m++)
        {
            Apply(m); FormatBits(m);
            var s = Penalty(mod, size);
            if (s < bestScore) { bestScore = s; best = m; }
            Apply(m);
        }
        Apply(best); FormatBits(best);
        return mod;
    }

    private static bool Masked(int m, int x, int y) => m switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    private static int Penalty(bool[][] mod, int size)
    {
        var score = 0;
        var dark = 0;
        var lines = new List<string>(size * 2);
        for (var y = 0; y < size; y++) lines.Add(string.Create(size, (mod, y), static (span, st) => { for (var x = 0; x < span.Length; x++) span[x] = st.mod[st.y][x] ? '1' : '0'; }));
        for (var x = 0; x < size; x++) lines.Add(string.Create(size, (mod, x), static (span, st) => { for (var y = 0; y < span.Length; y++) span[y] = st.mod[y][st.x] ? '1' : '0'; }));
        foreach (var line in lines)
        {
            for (int i = 0, run = 1; i < size; i++)
            {
                if (i > 0 && line[i] == line[i - 1]) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                else run = 1;
            }
            foreach (var pat in new[] { "10111010000", "00001011101" })
                for (var at = line.IndexOf(pat, StringComparison.Ordinal); at >= 0; at = line.IndexOf(pat, at + 1, StringComparison.Ordinal)) score += 40;
        }
        for (var y = 0; y < size - 1; y++)
            for (var x = 0; x < size - 1; x++)
            {
                var c = mod[y][x];
                if (c == mod[y][x + 1] && c == mod[y + 1][x] && c == mod[y + 1][x + 1]) score += 3;
            }
        foreach (var row in mod) foreach (var c in row) if (c) dark++;
        score += ((int)Math.Ceiling(Math.Abs(dark * 20 - size * size * 10) / (double)(size * size)) - 1) * 10;
        return score;
    }

    /// <summary>The modules as rows (true is dark). Throws when the text does not fit into version 10 at level M (213 bytes).</summary>
    public static bool[][] Matrix(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var v = PickVersion(bytes.Length);
        if (v == 0) throw new ArgumentException("QR: the text is too long.", nameof(text));
        return Build(v, CodewordsFor(bytes, v));
    }

    /// <summary>The picture as the commands of one SVG path: a row of dark modules is one box, so the code stays small. <paramref name="border"/> modules of light ground around it.</summary>
    public static string PathData(bool[][] matrix, int border = 4)
    {
        var n = matrix.Length;
        var d = new StringBuilder();
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                if (!matrix[y][x]) continue;
                var run = 1;
                while (x + run < n && matrix[y][x + run]) run++;
                d.Append('M').Append(x + border).Append(' ').Append(y + border).Append('h').Append(run).Append("v1h-").Append(run).Append('z');
                x += run - 1;
            }
        return d.ToString();
    }
}

/// <summary>
/// A QR code as one inline SVG, drawn on the server (no script, PAGE-01). Light ground and a border of 4 modules, so it reads in the dark scheme too; it scales with the width
/// of its box (<c>.qr</c>). <paramref name="labelKey"/> is the text key of its accessible name.
/// </summary>
public sealed class QrCode(string text, string labelKey) : IComponent
{
    private const int Border = 4;

    public void Write(ref Html h)
    {
        var matrix = Qr.Matrix(text);
        var total = (matrix.Length + Border * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        h.Open(Tag.Div); h.Class("qr"u8);
        h.Open(Tag.Svg); h.Set(Attr.Viewbox, "0 0 " + total + " " + total); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.ShapeRendering, "crispEdges");
        h.Open(Tag.Rect); h.Set(Attr.Width, total); h.Set(Attr.Height, total); h.Set(Attr.Fill, "#fff"); h.Close(Tag.Rect);
        h.Open(Tag.Path); h.Set(Attr.D, Qr.PathData(matrix, Border)); h.Set(Attr.Fill, "#000"); h.Close(Tag.Path);
        h.Close(Tag.Svg);
        h.Close(Tag.Div);
    }
}
