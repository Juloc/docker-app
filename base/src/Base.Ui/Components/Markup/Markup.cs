namespace Base.Ui;

/// <summary>Writes into the page.</summary>
public delegate void WriteTo(ref Html h);

/// <summary>A piece of markup written by a function (decision 651): for a cell or a part that is a few lines and needs no class of its own. It has no look; what the function writes is the whole of it.</summary>
public sealed class Markup(WriteTo write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}
