using Base.Core;

namespace Base.Ui;

/// <summary>The words for an error that belongs to no field, as a notice at the top of a form or a dialog; nothing when the form has no such problem.</summary>
public sealed class ProblemNotice(Error? problem) : IComponent
{
    public void Write(ref Html h)
    {
        if (problem is null) return;
        Notice.Danger(new ProblemText(problem)).Write(ref h);
    }
}


/// <summary>
/// The question before a step that cannot be undone, as a small dialog page (DIALOG-01), like <see cref="Confirm"/> but with a question made of components (a device's name is a text of the page's language, a person's name is data).
/// The button names the action; "Cancel" leads back; the button posts to <paramref name="action"/>.
/// </summary>
public sealed class ConfirmDialog(string titleKey, IComponent[] question, string confirmKey, string action, string cancelHref, bool danger = true, string icon = Ic.Trash, Error? problem = null) : IComponent
{
    internal string CancelHref => cancelHref;

    /// <summary>The id of the form the button names (<c>form="..."</c>); two questions on one page (a catalogue) need two ids.</summary>
    public string Id { get; init; } = "confirm-form";

    /// <summary>The purpose of the step the button posts to: the button is then the step's confirmation (<see cref="Form.Confirms"/>, decision 465).</summary>
    public string? Confirms { get; init; }

    /// <summary>Fields the question asks besides the button (a group of choice tiles): they are written inside the form, so they are posted with it. None: the form holds only its token.</summary>
    public IComponent[]? Fields { get; init; }

    /// <summary>Words of the page that fill places of the title ("Stop {name}?"): the title names the thing, as <see cref="Confirm.TitleValues"/> does; each is encoded.</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    public void Write(ref Html h)
    {
        var id = Id;
        // what the logic refused (the last administrator, a person who acts on themselves) stands at the top, in words
        var body = new IComponent[question.Length + 2];
        body[0] = new ProblemNotice(problem);
        for (var i = 0; i < question.Length; i++) body[i + 1] = question[i];
        body[^1] = new Form(action, Fields ?? []) { Id = id, Layout = Fields is { Length: > 0 } ? "stack" : "", Confirms = Confirms };
        new DialogCard(titleKey, cancelHref, body, [],
            [new LinkButton(cancelHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button(confirmKey, danger ? ButtonKind.Confirm : ButtonKind.Primary) { FormId = id, IconName = icon }],
            size: 's') { TitleValues = TitleValues }.Write(ref h);
    }
}

/// <summary>A line of quiet text in a dialog, by key.</summary>
public sealed class Muted(IComponent content) : IComponent
{
    /// <summary>Quiet words inside a line (the second fact of a cell, the host before a path): a span that stays in the line, instead of a paragraph of its own.</summary>
    public bool Inline { get; init; }

    public Muted(string key) : this(new T(key)) { }

    public void Write(ref Html h)
    {
        var tag = Inline ? Tag.Span : Tag.P;
        h.Open(tag); h.Class("muted"u8); content.Write(ref h); h.Close(tag);
    }
}

/// <summary>Fixed-width text in a line: a code, an address, an amount in columns. The class `mono` is the base's own (the font of code); a string is literal text, written encoded.</summary>
public sealed class MonoText(IComponent content) : IComponent
{
    public MonoText(string text) : this(new Text(text)) { }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("mono"u8); content.Write(ref h); h.Close(Tag.Span);
    }
}

/// <summary>
/// An address in a line or a cell (a host name, a path, the target of a redirect) that breaks at its dots and slashes when it does not fit, never in the middle of a word: a <c>wbr</c> after each of them. What a person copies is the address as it is.
/// A single part longer than the line breaks as the place around it says.
/// </summary>
public sealed class AddressText(string address) : IComponent
{
    public void Write(ref Html h) => Broken(ref h, address, "./");

    /// <summary>The text with a <c>wbr</c> after every run of the characters of <paramref name="ends"/> (not at its end): nothing is added to what a person copies.</summary>
    internal static void Broken(ref Html h, ReadOnlySpan<char> rest, ReadOnlySpan<char> ends)
    {
        while (rest.IndexOfAny(ends) is var at && at >= 0 && at < rest.Length - 1)
        {
            while (at + 1 < rest.Length && ends.Contains(rest[at + 1])) at++;      // "https://" is one end, not three
            if (at == rest.Length - 1) break;
            h.Text(rest[..(at + 1)]); h.Open(Tag.Wbr);
            rest = rest[(at + 1)..];
        }
        h.Text(rest);
    }
}
