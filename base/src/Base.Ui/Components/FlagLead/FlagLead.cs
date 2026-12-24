namespace Base.Ui;

/// <summary>
/// The flag of a country as the lead of a row, in the place and size of a <see cref="Lead"/>: an address that was turned away shows where it comes from. Without a known country the plain lead with <paramref name="icon"/> stands there,
/// so the names of a list keep one left edge.
/// </summary>
public sealed class FlagLead(string? code, string icon) : IComponent
{
    public void Write(ref Html h)
    {
        var key = (code ?? "").Trim().ToLowerInvariant();
        if (!Flag.Known.Value.Contains(key)) { new Lead(icon).Write(ref h); return; }
        h.Use("c/FlagLead.css");
        h.Open(Tag.Span); h.Class("dot"u8); h.Class("flag-lead"u8); new Flag(key) { Width = 28 }.Write(ref h); h.Close(Tag.Span);
    }
}
