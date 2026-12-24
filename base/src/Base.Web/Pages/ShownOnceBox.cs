using Base.Ui;

namespace Base.Web;

/// <summary>
/// A secret shown once (decision 460, from the JulOS thread's recovery key; the look of the base's recovery codes, AUTH-07): the values in a box in a fixed-width face, and two buttons, Copy and Download. Download is a plain link with
/// <c>download</c> to a small text file the SERVER wrote into the address (<see cref="Html.SetTextFile"/>), so it works without script; Copy is wired by the script of the kit and stays hidden without it. The values live only in this answer:
/// the page that shows them answers <c>no-store</c>, and no request carries them back.
/// </summary>
/// <param name="values">What is shown, one box per value (a key: one value; codes: several).</param>
/// <param name="fileName">The name of the downloaded file (letters, digits, dot, dash), for example <c>recovery-key.txt</c>.</param>
/// <param name="fileText">The whole text of the file (the app's name, the date and the values, as the page wants them).</param>
public sealed class ShownOnceBox(IReadOnlyList<string> values, string fileName, string fileText) : IComponent
{
    public void Write(ref Html h)
    {
        if (fileName.Length is 0 or > 60 || !fileName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) throw new ArgumentException("A file name is 1 to 60 letters, digits, dots, dashes or underscores.", nameof(fileName));
        h.Use("kit.js");
        h.Open(Tag.Div); h.Class("rc"u8); h.Class("stack"u8); h.Class("s"u8);
        h.Open(Tag.Div); h.Class("codes"u8); if (values.Count == 1) h.Class("one"u8);
        foreach (var value in values) { h.Open(Tag.Span); h.Text(value); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cluster"u8); h.Class("end"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("rc-copy"u8); h.Set(Attr.Type, "button");
        Icon.WriteSmall(ref h, Ic.Copy);
        h.Open(Tag.Span); h.Class("rc-label"u8); h.T("recovery.copy"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rc-done"u8); h.T("recovery.copied"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("rc-download"u8); h.Set(Attr.Download, fileName); h.SetTextFile(Attr.Href, fileText);
        Icon.WriteSmall(ref h, "download");
        h.Open(Tag.Span); h.T("recovery.download"); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
