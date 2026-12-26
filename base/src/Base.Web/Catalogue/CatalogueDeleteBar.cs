using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The live sample of the delete key (decision 1015): a page whose action bar has one, two or four other actions beside the delete action, with short or long words (<c>?others=1|2|4&amp;long=1&amp;job=1</c>).</summary>
[Page(CatalogueDeleteBarPage.Path, Permissions.Session)]
[Budget(Kb = 120)]
internal sealed class CatalogueDeleteBarPage(CatalogueJobs jobs) : Page
{
    public const string Path = "/base/catalog/delete-bar";
    private int _others;
    private bool _long, _job;
    private Guid _who;

    public override ValueTask Load(PageContext c)
    {
        _others = Math.Clamp(c.QueryInt("others") ?? 2, 1, 4);
        _long = c.Query("long") == "1";
        _job = c.Query("job") == "1";
        _who = c.Caller!.UserId;
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("catalog.del.title");
        var key = _long ? "catalog.del.long." : "catalog.del.short.";
        List<IComponent> actions = [];
        string[] icons = [Ic.Check, Ic.Inbox, Ic.Copy, Ic.Send];
        for (var i = 0; i < _others; i++) actions.Add(new LinkButton(Path, key + (i + 1), i == 0 ? ButtonKind.Primary : ButtonKind.Tonal) { IconName = icons[i] });
        if (_job) actions.Add(jobs.A(_who));
        actions.Add(new PostButton(Path, "common.delete") { Kind = ButtonKind.QuietDanger, IconName = Ic.Trash });
        page.Add(new ActionBar(null, null, [.. actions]));
        page.Add(new Card(null, new Muted("catalog.del.text")));
    }
}
