using Base.Core;

namespace Base.Ui;

/// <summary>
/// The card of the door and of an app's own public page (a page a visitor sees without the shell: "signed in, go on", "refused"), in the look of <c>authCard()</c> of <c>ui/gate.js</c> (the same classes, so the same pictures): the mark and the name of the app, one line, the marker of
/// a setup, what the page needs (<paramref name="body"/>: links, buttons, a <see cref="Form"/>; <paramref name="line"/>, <paramref name="problem"/> and the steps are optional: null, null, 0, 0). A failure that belongs to no field is written under the head, as the 0.x door wrote it. Without script, so no language or theme buttons:
/// the page follows the browser's language and the system's scheme.
/// </summary>
public sealed class AuthCard(Glyph mark, string titleKey, IComponent? line, Error? problem, int step, int of, params IComponent[] body) : IComponent
{
    /// <summary>The title as a component, where it carries a word of the data (the first start's "Welcome to {app}"); without it the title is the text <c>titleKey</c>.</summary>
    public IComponent? Title { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("auth-card"u8);
        h.Open(Tag.Div); h.Class("auth-head"u8);
        h.Open(Tag.Span); h.Class("btile"u8); mark.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Div);
        h.Open(Tag.H1); h.Class("auth-title"u8); if (Title is not null) Title.Write(ref h); else h.T(titleKey); h.Close(Tag.H1);
        if (line is not null) { h.Open(Tag.P); h.Class("auth-line"u8); line.Write(ref h); h.Close(Tag.P); }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        if (problem is not null)
        {
            h.Open(Tag.Div); h.Class("auth-note"u8);
            new Notice("danger", new ProblemText(problem)).Write(ref h);
            h.Close(Tag.Div);
        }
        if (of > 0) new Steps(step, of).Write(ref h);
        foreach (var part in body) part.Write(ref h);
        h.Close(Tag.Div);
    }
}
