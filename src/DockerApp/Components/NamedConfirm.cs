using Base.Ui;

namespace DockerApp;

/// <summary>
/// The question before a step, as the base's dialog card with the thing named in its title ("Stop demo?"). The base's <c>Confirm</c> names the thing but holds one line of question; the base's <c>ConfirmDialog</c> holds
/// a question of components but cannot name the thing in the title.
/// // stopgap until base's ConfirmDialog has TitleValues (CODE-07, C-14): reported to the base chief chat.
/// </summary>
public static class NamedConfirm
{
    /// <summary>The card with the one button that confirms the step; "Cancel" and the cross lead back to <paramref name="cancelHref"/>.</summary>
    public static DialogCard Ask(string titleKey, string name, IComponent[] question, string confirmKey, string action, string cancelHref, bool danger = true, string icon = Ic.Trash)
    {
        const string id = "confirm-form";
        IComponent[] body = [.. question, new Form(action) { Id = id, Layout = "" }];
        return new DialogCard(titleKey, cancelHref, body, [],
            [new LinkButton(cancelHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button(confirmKey, danger ? ButtonKind.Danger : ButtonKind.Primary) { FormId = id, IconName = icon }],
            size: 's') { TitleValues = [("name", name)] };
    }

    /// <summary>The card of a step that cannot be taken (the reason stands in the question): only a way back.</summary>
    public static DialogCard Refused(string titleKey, string name, IComponent[] question, string backHref) =>
        new(titleKey, backHref, question, [], [new LinkButton(backHref, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's') { TitleValues = [("name", name)] };
}
