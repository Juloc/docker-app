namespace Base.Ui;

/// <summary>
/// A block of form fields that shows only while the control <paramref name="name"/> of the form holds one of <paramref name="values"/> (a chosen radio, segmented option, tile, select option, or a ticked box with the value <c>1</c>),
/// with no script: <c>&lt;div class="stack" data-if="x"&gt;</c>, and the kit's static CSS hides it unless a <c>:checked</c> mark of the same slot is in the form (see <see cref="FormState.When"/>). With <see cref="Not"/> it is the other way:
/// shown unless the value is one of them. Two conditions at once (kind is chore AND who is rota): nest two. Either value: give several values. The part registers its condition in its constructor, so the controls, written after the page tree is built, mark their options.
/// <para>
/// <b>No required fields inside:</b> a hidden block's <c>required</c> field still blocks the submit in the browser, and the server must ignore what does not apply (a hidden block's values are posted too). A browser without <c>:has</c> shows every block, so the
/// server never trusts that a hidden field was left empty. The control must stand in the same <c>form</c>, written from the same <see cref="FormState"/>; at most 16 different conditions per state.
/// </para>
/// </summary>
public sealed class ShownWhen(FormState state, string name, string[] values, params IComponent[] parts) : IComponent
{
    private static readonly Attr DataIf = Attr.Data("if"), DataUnless = Attr.Data("unless");
    private readonly string _slot = state.When(name, values);

    /// <summary>Shown unless the control holds one of the values (<c>data-unless</c>).</summary>
    public bool Not { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("stack"u8); h.Set(Not ? DataUnless : DataIf, _slot);
        foreach (var p in parts) p.Write(ref h);
        h.Close(Tag.Div);
    }
}
