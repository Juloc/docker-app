using System.Text;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The recovery codes, shown once (AUTH-07), with two buttons as 0.x had them: Copy and Download. Download is a plain link with <c>download</c> to a small text file the SERVER wrote into the address (<see cref="Html.SetTextFile"/>), so it works without
/// script: the app's name, the date and one code per line, nothing else. The codes live only in this answer, as they do on the page: no request carries them, and the answer is <c>no-store</c>. Copy is a button the script of the kit wires to the
/// clipboard (<c>kit.js</c>); it stays hidden until the script has marked the box, so without script there is nothing that could not work.
/// </summary>
internal sealed class RecoveryCodesBox(string appName, string date, IReadOnlyList<string> codes) : IComponent
{
    public const string FileName = "recovery-codes.txt";

    /// <summary>The date written into the file: today in UTC, as <c>2026-12-03</c> (the time comes from the one clock, CODE-05).</summary>
    public static string Today(TimeProvider clock) => clock.GetUtcNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The text of the file: the name of the app, the date, an empty line and one code per line.</summary>
    public static string FileText(string appName, string date, IEnumerable<string> codes)
    {
        var b = new StringBuilder();
        b.Append(appName).Append('\n').Append(date).Append("\n\n");
        foreach (var code in codes) b.Append(code).Append('\n');
        return b.ToString();
    }

    public void Write(ref Html h)
    {
        h.Use("kit.js");
        h.Open(Tag.Div); h.Class("rc"u8); h.Class("stack"u8); h.Class("s"u8);
        h.Open(Tag.Div); h.Class("codes"u8);
        foreach (var code in codes) { h.Open(Tag.Span); h.Text(code); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cluster"u8); h.Class("end"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("rc-copy"u8); h.Set(Attr.Type, "button");
        Icon.Write(ref h, Ic.Copy);
        h.Open(Tag.Span); h.Class("rc-label"u8); h.T("recovery.copy"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rc-done"u8); h.T("recovery.copied"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("rc-download"u8); h.Set(Attr.Download, FileName); h.SetTextFile(Attr.Href, FileText(appName, date, codes));
        Icon.Write(ref h, "download");
        h.Open(Tag.Span); h.T("recovery.download"); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
