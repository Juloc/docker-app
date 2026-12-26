namespace Base.Ui;

/// <summary>One action of <see cref="FitActions"/>: a link to a page or, with <paramref name="Dialog"/>, to a dialog over this one. <paramref name="Danger"/> tints it red (delete).</summary>
public sealed record FitAction(string Href, string LabelKey, string Icon, bool Dialog = false, bool Danger = false, bool Primary = false);

/// <summary>
/// The actions of one thing inside its card (a person, a machine): buttons side by side where there is room, and below 560 px of the card one "⋮" that holds them all, so a phone shows one key instead of a block of buttons.
/// Both are written; the stylesheet shows one (no script, nothing moves after load). Links only: a step that posts has its own page or dialog that asks.
/// </summary>
/// <param name="menuLabelKey">The words of the "⋮" for a screen reader and as its title.</param>
public sealed class FitActions(string menuLabelKey, params FitAction[] actions) : IComponent
{
    public void Write(ref Html h)
    {
        if (actions.Length == 0) return;
        h.Use("c/FitActions.css");
        h.Open(Tag.Div); h.Class("fit-actions"u8);
        h.Open(Tag.Div); h.Class("fa-keys"u8);
        foreach (var a in actions)
            new LinkButton(a.Href, a.LabelKey, a.Danger ? ButtonKind.QuietDanger : a.Primary ? ButtonKind.Primary : ButtonKind.Outline) { IconName = a.Icon, Dialog = a.Dialog }.Write(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("fa-menu"u8);
        new Menu(menuLabelKey, [.. actions.Select(a => MenuItem.Link(a.LabelKey, a.Href, a.Icon, danger: a.Danger, dialog: a.Dialog))]).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
