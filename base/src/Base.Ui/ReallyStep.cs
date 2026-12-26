using Base.Service;

namespace Base.Ui;

/// <summary>
/// "Really?" for a critical step (AUTH-15, decision 762, the owner, 15 December 2026): the question that stands over the SAME page when a post reached a service with a <see cref="ServiceInfo.StepUp"/> that no press had confirmed. It is written by the server,
/// so it works without script (PAGE-01): a dialog over the page (<see cref="DialogCard.Over"/>), the words of the purpose (<c>stepup.for.&lt;purpose&gt;</c>, when it has some), Cancel (back to the page as a visit) and one button that posts the very same
/// form again, to the same address, with the confirm field (<see cref="StepUpRule.ButtonField"/>) and the session's form token. The step then runs at once and the person lands where the form said, as after any form. Nobody is asked to sign in again.
/// The values are the post's own, written back as hidden fields of this one form for the person who typed them (the answer is never stored or cached).
/// </summary>
internal sealed class ReallyStep(string purpose, string action, string cancelHref, IReadOnlyList<KeyValuePair<string, string>> fields) : IComponent
{
    private const string FormId = "really-form";

    public void Write(ref Html h)
    {
        new DialogCard("stepup.title", cancelHref,
            [new PurposeLine(purpose), new Muted("stepup.press"), new SameForm(purpose, action, fields)],
            [],
            [new LinkButton(cancelHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("stepup.confirm", ButtonKind.Confirm) { FormId = FormId, IconName = Ic.Shield }],
            size: 's') { Over = true }.Write(ref h);
    }

    /// <summary>What is about to happen, in words, when the purpose has a text of its own (<c>stepup.for.&lt;purpose&gt;</c>); nothing for a purpose that has none.</summary>
    private sealed class PurposeLine(string purpose) : IComponent
    {
        public void Write(ref Html h)
        {
            var key = "stepup.for." + purpose;
            if (purpose.Length is > 0 and <= 60 && h.Texts.Has(key)) new Muted(key).Write(ref h);
        }
    }

    /// <summary>The form of the question: the post's fields as hidden fields, the purpose in the confirm field, and the token the form writes itself.</summary>
    private sealed class SameForm(string purpose, string action, IReadOnlyList<KeyValuePair<string, string>> fields) : IComponent
    {
        public void Write(ref Html h)
        {
            Form.Begin(ref h, action, "", FormId);
            foreach (var (name, value) in fields)
            {
                h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
            }
            if (purpose.Length > 0) Form.WriteConfirms(ref h, purpose);
            h.Close(Tag.Form);
        }
    }
}
