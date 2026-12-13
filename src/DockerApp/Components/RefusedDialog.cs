using Base.Ui;

namespace DockerApp;

/// <summary>The card of a step that cannot be taken: the reason stands in the question, the title names the thing, and there is only a way back (the base's <c>ConfirmDialog</c> always carries a confirming button).</summary>
public static class RefusedDialog
{
    public static DialogCard Card(string titleKey, string name, IComponent[] question, string backHref) =>
        new(titleKey, backHref, question, [], [new LinkButton(backHref, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's') { TitleValues = [("name", name)] };
}
