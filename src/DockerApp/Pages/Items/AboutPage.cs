using Base.Ui;

namespace DockerApp.Items;

/// <summary>A page that needs no session: it says so with <see cref="PageAttribute.Public"/>. It greets a signed-in person by name.</summary>
[Page("/about", PageAttribute.Public)]
public sealed class AboutPage : Page
{
    private string? _name;

    public override ValueTask Load(PageContext c)
    {
        _name = c.Caller?.Name;
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("about.title")
            .Add(new El(Tag.P, new T("about.text")));
        if (_name is not null) page.Add(new El(Tag.P, new Text(_name)));
    }
}
