namespace Base.Ui;

/// <summary>
/// A whole percent of the page as two classes, the tens (<c>pt-0</c> to <c>pt-10</c>) and the ones (<c>po-0</c> to <c>po-9</c>): the stylesheet makes the number of them (<c>--pt * 10 + --po</c>), so the server can write any value from 0 to 100
/// into the first byte with 21 short rules and no style attribute (SEC-02). Used by the slider (its filled part) and the size of the media cards.
/// </summary>
internal static class PercentClass
{
    private static readonly string[] Tens = ["pt-0", "pt-1", "pt-2", "pt-3", "pt-4", "pt-5", "pt-6", "pt-7", "pt-8", "pt-9", "pt-10"];
    private static readonly string[] Ones = ["po-0", "po-1", "po-2", "po-3", "po-4", "po-5", "po-6", "po-7", "po-8", "po-9"];

    public static void Write(ref Html h, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        h.Class(Tens[percent / 10]); h.Class(Ones[percent % 10]);
    }
}
