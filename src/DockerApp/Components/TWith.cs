using Base.Ui;

namespace DockerApp;

/// <summary>A text of the texts files with one place for a word of the page itself (<c>{name}</c> in the text); the value is encoded when it is written.</summary>
public sealed class TWith(string key, string name, string value) : IComponent
{
    public void Write(ref Html h) => h.T(key, name, value);
}
