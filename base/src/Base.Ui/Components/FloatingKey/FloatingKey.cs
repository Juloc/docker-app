namespace Base.Ui;

/// <summary>
/// Below 900 px a key that waits for the person floats above the phone's menu instead of standing in the top bar; wider it is not there. Give the same key of the page's <see cref="ActionBar"/> the data attribute
/// <c>data-floats</c> (<see cref="LinkButton.Data"/>), so the top bar leaves it out while this one floats.
/// </summary>
public sealed class FloatingKey(IComponent key) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FloatingKey.css");
        h.Open(Tag.Div); h.Class("float-key"u8);
        key.Write(ref h);
        h.Close(Tag.Div);
    }
}
