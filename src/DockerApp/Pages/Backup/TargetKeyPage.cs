using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;

namespace DockerApp.Backup;

/// <summary>Where the key of one target lies (decision 210): two tiles and one honest sentence. Saving applies it at once where the target can be reached, else with the next backup.</summary>
[Page("/backup/targets/{id}/key", BasePermissions.Settings, MaxBody = 4096)]
public sealed class TargetKeyPage(ReadMachineBackup read, SetTargetKeyByPerson save) : Page
{
    private TargetView? _target;

    private static Guid IdOf(PageContext c) => Guid.TryParse(c.Route("id"), out var id) ? id : Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _target = result.Value.Targets.FirstOrDefault(t => t.Id == IdOf(c));
        if (_target is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var mode = form.Get("mode");
        if (mode is not ("beside" or "recovery")) return PageResult.Again(Error.Invalid("mode", "Choose where the key lies."));
        var result = await c.Run(save, new KeyModeInput(IdOf(c), mode == "beside"));
        return result.Ok ? PageResult.Redirect("/backup", "backup.key_saved") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var t = _target!;
        var action = "/backup/targets/" + t.Id.ToString("N") + "/key";
        page.Title("backup.key_title").Back("/backup").Layout("narrow stack");
        var tiles = new Tile[] { new("beside", "backup.key.beside", "backup.key.beside_line"), new("recovery", "backup.key.recovery", "backup.key.recovery_line") };
        page.Add(new Form(action,
            new Card(null, new ProblemNotice(Form.Problem), new El(Tag.P, new Text(t.Source == "nas" ? "NAS" : t.Name)), new ChoiceTiles("mode", "backup.key_title", Form, tiles, t.KeyBeside ? "beside" : "recovery"), new Muted("backup.key.sentence"))) { Id = "key-form" });
        page.Add(new ActionBar(null, null, new Button("backup.key_save", ButtonKind.Primary) { FormId = "key-form", IconName = Ic.Check }) { Pill = true });
    }
}
