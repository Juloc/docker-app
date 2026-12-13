namespace Base.Core;

/// <summary>
/// Folds the forms of a text that look the same to a person but differ in code points, so two texts compare equal when they read equal (decision 583): full-width ASCII, the common ligatures, and a letter followed by a combining mark. The apps run with
/// <c>InvariantGlobalization</c> (their containers have no ICU), where <see cref="string.Normalize()"/> does not do this, so the base keeps one small table of its own (pure code, no culture, no database, linear time). Case is kept: compare with
/// <see cref="StringComparison.OrdinalIgnoreCase"/> or fold the case yourself afterwards. Nothing else is touched: a letter without a precomposed form, a mark after a mark, a mark after a non-letter, <c>ß</c>, and every other code point stay as they are.
/// <list type="bullet">
/// <item>Full-width ASCII <c>U+FF01</c> to <c>U+FF5E</c> becomes ASCII <c>!</c> to <c>~</c>, and the ideographic space <c>U+3000</c> a space.</item>
/// <item>The ligatures <c>U+FB00</c> to <c>U+FB06</c> become their letters (<c>ﬀ ff</c>, <c>ﬁ fi</c>, <c>ﬂ fl</c>, <c>ﬃ ffi</c>, <c>ﬄ ffl</c>, <c>ﬅ st</c>, <c>ﬆ st</c>).</item>
/// <item>A Latin letter A to Z or a to z followed by a combining grave, acute, circumflex, tilde, diaeresis, ring, caron or cedilla (<c>U+0300 0301 0302 0303 0308 030A 030C 0327</c>) becomes the one precomposed letter when the Unicode has it
/// (<c>u</c> + diaeresis gives <c>ü</c>; <c>x</c> + acute stays as it is).</item>
/// </list>
/// </summary>
public static class TextFold
{
    private const char Ideographic = '\u3000';

    // for each combining mark: the letters it composes with and the precomposed letters, in the same order (Unicode canonical composition of letter + mark, only where it is ONE code point)
    private static readonly (char Mark, string Letters, string Composed)[] Marks =
    [
        ('\u0300', "AEINOUWYaeinouwy", "ÀÈÌǸÒÙẀỲàèìǹòùẁỳ"),   // grave
        ('\u0301', "ACEGIKLMNOPRSUWYZacegiklmnoprsuwyz", "ÁĆÉǴÍḰĹḾŃÓṔŔŚÚẂÝŹáćéǵíḱĺḿńóṕŕśúẃýź"),   // acute
        ('\u0302', "ACEGHIJOSUWYZaceghijosuwyz", "ÂĈÊĜĤÎĴÔŜÛŴŶẐâĉêĝĥîĵôŝûŵŷẑ"),   // circumflex
        ('\u0303', "AEINOUVYaeinouvy", "ÃẼĨÑÕŨṼỸãẽĩñõũṽỹ"),   // tilde
        ('\u0308', "AEHIOUWXYaehiotuwxy", "ÄËḦÏÖÜẄẌŸäëḧïöẗüẅẍÿ"),   // diaeresis
        ('\u030A', "AUauwy", "ÅŮåůẘẙ"),   // ring
        ('\u030C', "ACDEGHIKLNORSTUZacdeghijklnorstuz", "ǍČĎĚǦȞǏǨĽŇǑŘŠŤǓŽǎčďěǧȟǐǰǩľňǒřšťǔž"),   // caron
        ('\u0327', "CDEGHKLNRSTcdeghklnrst", "ÇḐȨĢḨĶĻŅŖŞŢçḑȩģḩķļņŗşţ"),   // cedilla
    ];

    private static readonly Dictionary<int, char> Compose = Build();

    private static Dictionary<int, char> Build()
    {
        var map = new Dictionary<int, char>();
        foreach (var (mark, letters, composed) in Marks)
        {
            if (letters.Length != composed.Length) throw new InvalidOperationException("The fold table is not aligned for the mark " + (int)mark);
            for (var i = 0; i < letters.Length; i++) map[Key(letters[i], mark)] = composed[i];
        }
        return map;
    }

    private static int Key(char letter, char mark) => (letter << 16) | mark;

    private static bool IsMark(char c) => c is '\u0300' or '\u0301' or '\u0302' or '\u0303' or '\u0308' or '\u030A' or '\u030C' or '\u0327';

    private static bool NeedsFold(char c) => IsMark(c) || c is Ideographic or (>= '\uFB00' and <= '\uFB06') or (>= '\uFF01' and <= '\uFF5E');

    /// <summary>The text with its full-width ASCII, ligatures and letter-plus-mark pairs folded; the very same string when there is nothing to fold.</summary>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var first = -1;
        for (var i = 0; i < text.Length; i++)
            if (NeedsFold(text[i])) { first = i; break; }
        if (first < 0) return text;

        var sb = new System.Text.StringBuilder(text.Length);
        sb.Append(text, 0, first);
        for (var i = first; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case Ideographic: sb.Append(' '); continue;
                case >= '\uFF01' and <= '\uFF5E': sb.Append((char)(c - 0xFEE0)); continue;
                case '\uFB00': sb.Append("ff"); continue;
                case '\uFB01': sb.Append("fi"); continue;
                case '\uFB02': sb.Append("fl"); continue;
                case '\uFB03': sb.Append("ffi"); continue;
                case '\uFB04': sb.Append("ffl"); continue;
                case '\uFB05' or '\uFB06': sb.Append("st"); continue;
            }
            if (IsMark(c) && sb.Length > 0 && Compose.TryGetValue(Key(sb[^1], c), out var one)) sb[^1] = one;
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
