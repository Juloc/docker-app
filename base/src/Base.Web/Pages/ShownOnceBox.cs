using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// A secret shown once (decision 460, the form of decision 985): the values in a field in a fixed-width face (one key: in one line, on a narrow box in two clean halves), and two buttons, Copy and Download. Download is a plain link with
/// <c>download</c> to a small text file the SERVER wrote into the address (<see cref="Html.SetTextFile"/>), so it works without script; Copy is wired by the script of the kit and stays hidden without it. With <see cref="GoOn"/> the box also holds the way on:
/// a tick "I have kept it" that the browser asks for before the button leads on, ticked by the script after a copy or a download. The values live only in this answer: the page that shows them answers <c>no-store</c>, no request carries them back and no address holds them.
/// </summary>
/// <param name="values">What is shown, one box per value (a key: one value; codes: several).</param>
/// <param name="fileName">The name of the downloaded file (letters, digits, dot, dash), for example <c>recovery-key.txt</c>.</param>
/// <param name="fileText">The whole text of the file (the app's name, the date and the values, as the page wants them).</param>
public sealed class ShownOnceBox(IReadOnlyList<string> values, string fileName, string fileText) : IComponent
{
    /// <summary>A heading with a key sign, when the box stands without one of the page's own.</summary>
    public string? TitleKey { get; init; }

    /// <summary>A sentence under the heading.</summary>
    public string? TextKey { get; init; }

    /// <summary>A path of this server the box leads on to (without a query): the person goes there once the secret was copied, downloaded or ticked as kept. Null: the page has its own way on (a form's <c>saved</c> box is ticked by a copy too).</summary>
    public string? GoOn { get; init; }

    /// <summary>The words of the button that leads on.</summary>
    public string GoOnKey { get; init; } = "common.next";

    public void Write(ref Html h)
    {
        if (fileName.Length is 0 or > 60 || !fileName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) throw new ArgumentException("A file name is 1 to 60 letters, digits, dots, dashes or underscores.", nameof(fileName));
        if (GoOn is not null && (!RequestChecks.IsLocalPath(GoOn) || GoOn.Contains('?'))) throw new ArgumentException("The way on of a secret is a path of this server without a query.", nameof(GoOn));
        h.Use("kit.js"); h.Use("c/ShownOnceBox.css");
        h.Open(Tag.Div); h.Class("rc"u8);
        if (TitleKey is not null)
        {
            h.Open(Tag.Div); h.Class("rc-head"u8);
            h.Open(Tag.Span); h.Class("rc-tile"u8); Icon.Write(ref h, "key"); h.Close(Tag.Span);
            h.Open(Tag.B); h.T(TitleKey); h.Close(Tag.B);
            h.Close(Tag.Div);
        }
        if (TextKey is not null) { h.Open(Tag.P); h.Class("rc-say"u8); h.T(TextKey); h.Close(Tag.P); }
        var halves = values.Count == 1 ? Halves(values[0]) : default;
        h.Open(Tag.Div); h.Class("codes"u8); if (values.Count == 1) { h.Class("one"u8); if (halves.First is null || Math.Max(halves.First.Length, halves.Second!.Length) > 24) h.Class("long"u8); }
        if (halves.First is { } first)
        {
            h.Open(Tag.Span);
            h.Open(Tag.Span); h.Class("kh"u8); h.Text(first); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("kh"u8); h.Text(halves.Second!); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        else foreach (var value in values) { h.Open(Tag.Span); h.Text(value); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("rc-keys"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("rc-copy"u8); h.Set(Attr.Type, "button");
        Icon.Write(ref h, Ic.Copy);
        h.Open(Tag.Span); h.T("recovery.copy"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.A); h.Class("btn"u8); h.Class("rc-download"u8); h.Set(Attr.Download, fileName); h.SetTextFile(Attr.Href, fileText);
        Icon.Write(ref h, "download");
        h.Open(Tag.Span); h.T("recovery.download"); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("rc-done"u8); h.Set(Attr.Role, "status"); h.AttrT(Attr.Data("ok"), "shownonce.copied"); h.AttrT(Attr.Data("no"), "shownonce.copy_failed"); h.Close(Tag.P);
        if (GoOn is { } on)
        {
            h.Open(Tag.Form); h.Class("rc-go"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, on);
            h.Open(Tag.Label); h.Class("check"u8);
            h.Open(Tag.Input); h.Class("rc-ack"u8); h.Set(Attr.Type, "checkbox"); h.Flag(Attr.Required);
            h.Open(Tag.Span); h.T("shownonce.kept"); h.Close(Tag.Span);
            h.Close(Tag.Label);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("wide"u8); h.Class("lg"u8); h.Set(Attr.Type, "submit");
            Icon.Write(ref h, Ic.Right);
            h.Open(Tag.Span); h.T(GoOnKey); h.Close(Tag.Span);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
        }
        h.Close(Tag.Div);
    }

    /// <summary>A key in two halves that are whole: cut after the middle dash (else in the middle); a short value stays one.</summary>
    internal static (string? First, string? Second) Halves(string value)
    {
        if (value.Length < 16) return default;
        var groups = value.Split('-');
        var cut = groups.Length >= 2 ? groups.Take((groups.Length + 1) / 2).Sum(g => g.Length + 1) : (value.Length + 1) / 2;
        return (value[..cut], value[cut..]);
    }
}
