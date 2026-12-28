namespace Base.Ui;

/// <summary>
/// Two to four quiet keys as one raised pill (decision 1106): what else one does with the thing above it. Below 900 px each key stands on its own, all of one width, so a finger finds them.
/// The keys are quiet ones (<see cref="ButtonKind.Quiet"/>, <see cref="ButtonKind.QuietDanger"/>) with an icon; where the pill stands is the page's.
/// </summary>
public sealed class KeyPill(params IComponent[] keys) : IComponent
{
    public void Write(ref Html h)
    {
        if (keys.Length == 0) return;
        h.Use("c/KeyPill.css");
        h.Open(Tag.Div); h.Class("key-pill"u8);
        foreach (var key in keys) key.Write(ref h);
        h.Close(Tag.Div);
    }
}
