using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Desk;

/// <summary>
/// The app has a desk (decision 389): the person's layout of the desktop is kept at the account as settings of the person (<see cref="DeskRules"/>). Allowed only together with <see cref="BaseAppOptions.Connect"/> (the desk shows
/// the apps that are connected to this one); the start fails otherwise. Without it there is no desk setting and no door.
/// </summary>
public sealed record DeskOptions;

/// <summary>Marks a service that exists only for an app that sets <see cref="BaseAppOptions.Desk"/>: its address is not mapped otherwise.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class OnlyWithDeskAttribute : Attribute;

internal static class DeskServices
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The desk of the stored settings (as <c>PersonAsync</c> gives them, only the declared keys): a value that no rule accepts any more is dropped, the dock falls back to the bottom.</summary>
    internal static DeskState Read(SettingRules rules, IReadOnlyDictionary<string, string> stored)
    {
        List<T> List<T>(string key)
        {
            if (!stored.TryGetValue(key, out var json) || rules.Find(SettingScope.Person, key) is not { } rule) return [];
            try
            {
                using var doc = JsonDocument.Parse(json);
                return rule.Normalize(doc.RootElement.Clone()) is { } ok ? JsonSerializer.Deserialize<List<T>>(ok, Json) ?? [] : [];
            }
            catch (JsonException) { return []; }
        }

        var dock = DeskState.DefaultDock;
        if (stored.TryGetValue(DeskRules.Dock, out var d))
            try { if (JsonSerializer.Deserialize<string>(d, Json) is { } side && DeskRules.DockSides.Contains(side)) dock = side; } catch (JsonException) { }
        return new DeskState(dock, List<string>(DeskRules.Pinned), List<string>(DeskRules.Favourites), List<DeskFolder>(DeskRules.Folders), List<DeskWidget>(DeskRules.Widgets), List<DeskWindow>(DeskRules.Windows), List<string>(DeskRules.Sources));
    }
}

/// <summary>The person's desk, in one statement on the request's read connection. Any signed-in person; the statement names the caller (DATA-03).</summary>
[NoTool("the desk is the person's own screen, not a thing for an AI to read")]
[OnlyWithDesk]
public sealed class ReadDesk(SettingRules rules) : Service<None, DeskState>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<DeskState>> Run(Call<None> c) =>
        DeskServices.Read(rules, await c.Sql.PersonAsync(rules, c.UserId, c.Ct));
}

/// <summary>
/// One change of the desk. <see cref="Kind"/> is <c>pin</c> and <c>favourite</c> (<see cref="Value"/> is the app, <see cref="On"/> says add or take away), <c>dock</c> (<see cref="Value"/> is the side), <c>folder</c> (the folder
/// <see cref="Name"/> holds exactly <see cref="Apps"/>; none: the folder is gone), <c>widget</c> (<see cref="Value"/> is the app, <see cref="Widget"/> and <see cref="Size"/> the widget; <see cref="On"/> adds or takes away),
/// <c>windows</c> (the whole layout, <see cref="Windows"/>) and <c>sources</c> (the switched-on sources, <see cref="Apps"/>). There is no person in it: it is always the caller's own desk.
/// </summary>
public sealed record DeskChange(string Kind, string? Value = null, bool On = true, string? Name = null, IReadOnlyList<string>? Apps = null, IReadOnlyList<DeskWindow>? Windows = null, string? Widget = null, string? Size = null)
{
    public static readonly string[] Kinds = ["pin", "favourite", "folder", "dock", "windows", "widget", "sources"];

    /// <summary>The change a form without script posts: the fields <c>kind</c>, <c>value</c>, <c>name</c>, <c>widget</c>, <c>size</c>, <c>apps</c> (one or more), and <c>on</c> (<c>0</c> takes away; anything else adds). The windows are the script's.</summary>
    public static DeskChange FromForm(FormData form) =>
        new(form.Get("kind"), Blank(form.Get("value")), form.Get("on") != "0", Blank(form.Get("name")), form.GetAll("apps"), null, Blank(form.Get("widget")), Blank(form.Get("size")));

    private static string? Blank(string s) => s.Length == 0 ? null : s;
}

/// <summary>
/// Changes the caller's desk: one setting, read and written inside the write's transaction (AUTH-12), checked by the rule of its key like every setting (OPS-03). The statements take the caller's id, never an input (DATA-03): a person writes
/// only their own row. The script posts to <c>/api/desk</c> with the header <c>X-Base</c> and this origin; a page without script posts a form to the same service (<see cref="DeskChange.FromForm"/>).
/// </summary>
[NoTool("the desk is arranged by the person on the desktop")]
[OnlyWithDesk]
[ServiceEndpoint("POST", "/api/desk")]
public sealed class ChangeDesk(SettingRules rules) : Service<DeskChange, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(DeskChange i)
    {
        var v = new Validator();
        if (!DeskChange.Kinds.Contains(i.Kind)) { v.Fail("kind", Validator.NotValid); return v.Error; }
        switch (i.Kind)
        {
            case "pin" or "favourite": if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid); break;
            case "dock": if (i.Value is null || !DeskRules.DockSides.Contains(i.Value)) v.Fail("value", Validator.NotValid); break;
            case "folder":
                v.OptionalText("name", i.Name, DeskRules.MaxFolderName);
                if (string.IsNullOrWhiteSpace(i.Name)) v.Fail("name", Validator.Required);
                break;
            case "widget":
                if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid);
                if (!DeskRules.IsId(i.Widget)) v.Fail("widget", Validator.NotValid);
                if (i.On && (i.Size is null || !DeskRules.WidgetSizes.Contains(i.Size))) v.Fail("size", Validator.NotValid);
                break;
        }
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<DeskChange> c)
    {
        var i = c.In;
        (string Key, object Value) change = i.Kind switch
        {
            "pin" => (DeskRules.Pinned, Toggle([.. (await Current(c, DeskRules.Pinned)).Pinned], i.Value!, i.On)),
            "favourite" => (DeskRules.Favourites, Toggle([.. (await Current(c, DeskRules.Favourites)).Favourites], i.Value!, i.On)),
            "dock" => (DeskRules.Dock, i.Value!),
            "sources" => (DeskRules.Sources, i.Apps ?? []),
            "windows" => (DeskRules.Windows, i.Windows ?? []),
            "folder" => (DeskRules.Folders, Folders([.. (await Current(c, DeskRules.Folders)).Folders], i)),
            _ => (DeskRules.Widgets, Widgets([.. (await Current(c, DeskRules.Widgets)).Widgets], i)),
        };
        var (key, value) = change;
        // the rule decides what is stored; a value over a limit is refused here and nothing is written
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, DeskServices.Json));
        if (rules.Find(SettingScope.Person, key)!.Normalize(doc.RootElement.Clone()) is not { } stored)
        {
            var v = new Validator();
            v.Fail("value", Validator.OutOfRange);
            return v.Error!;
        }
        await c.Tx.ExecAsync(SettingsStore.UpsertManySql, c.Ct, c.UserId, new[] { key }, new[] { stored });
        return new None();
    }

    /// <summary>The desk as one key of it is stored now, read inside the transaction and locked (a second change of the same person waits); a value no rule accepts any more counts as empty.</summary>
    private async ValueTask<DeskState> Current(Call<DeskChange> c, string key)
    {
        var rows = await c.Tx.QueryAsync("select value::text from user_settings where user_id = $1 and key = $2 for update", r => r.GetString(0), c.Ct, c.UserId, key);
        return DeskServices.Read(rules, rows.Count == 0 ? new Dictionary<string, string>() : new Dictionary<string, string> { [key] = rows[0] });
    }

    private static List<string> Toggle(List<string> list, string id, bool on)
    {
        list.Remove(id);
        if (on) list.Add(id);
        return list;
    }

    private static List<DeskFolder> Folders(List<DeskFolder> list, DeskChange i)
    {
        var name = i.Name!.Trim();
        list.RemoveAll(f => AppSearch.Fold(f.Name) == AppSearch.Fold(name));
        if (i.Apps is { Count: > 0 }) list.Add(new DeskFolder(name, i.Apps));
        return list;
    }

    private static List<DeskWidget> Widgets(List<DeskWidget> list, DeskChange i)
    {
        list.RemoveAll(w => w.App == i.Value && w.Widget == i.Widget);
        if (i.On) list.Add(new DeskWidget(i.Value!, i.Widget!, i.Size!));
        return list;
    }
}
