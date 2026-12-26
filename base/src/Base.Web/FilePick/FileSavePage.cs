using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Files;

namespace Base.Web;

/// <summary>
/// The dialog "Save in Files" (decision 888), a page of its own that the script of the menu line fetches as a card: the Files app's save page in a frame, made from what the line carried (the app's id of the file, checked here), from the name and size the app's <see cref="IFileSaveSource"/> says for this person, and from
/// what this app is (<c>from</c> is the app's own name in the page's language, never a query value). Any signed-in person; without a connection with the right <c>files.save</c> it is a 404, as the menu line is not there either, and so is a file the hook does not give this person. It holds no data of the person. A person who is not connected with the hub gets one sentence and no frame.
/// </summary>
[Page(FilePick.SaveDialogPath, Permissions.Session)]
internal sealed class FileSavePage(IFilePickView view, BaseAppOptions options, HubPeople people, IEnumerable<IFileSaveSource> hooks) : Page
{
    private string _ref = "", _name = "", _token = "", _from = "";
    private long _size;
    private bool _ok, _linked;

    public override async ValueTask Load(PageContext c)
    {
        _ref = c.Query("ref") ?? "";
        _token = c.Caller?.FormToken ?? "";
        _from = options.NameOnPage(c);
        _ok = view.SaveOrigin is not null && _ref.Length is > 0 and <= 200 && !_ref.Any(char.IsControl);
        if (!_ok || c.Caller is not { } caller) { c.Fail(Base.Core.Error.NotFound()); return; }
        _linked = await people.SubOfAsync(caller.UserId, c.Ct) is not null;
        if (!_linked) return;
        if (hooks.LastOrDefault() is not { } hook || await hook.DescribeAsync(caller, _ref, c.Ct) is not { } thing) { c.Fail(Base.Core.Error.NotFound()); return; }
        _name = FileNames.Clean(thing.Name);
        _size = thing.Size is >= 0 and <= 1L << 40 ? thing.Size : 0;
    }

    /// <summary>The save page of the Files app for this file (the contract's <c>GET {files}/save?app=&amp;size=&amp;from=</c>; no file name in an address).</summary>
    private string FilesUrl() => view.SaveOrigin + "/save?app=" + Uri.EscapeDataString(view.AppId) + "&size=" + _size.ToString(System.Globalization.CultureInfo.InvariantCulture) + "&from=" + Uri.EscapeDataString(_from);

    public override void Define(PageBody page) =>
        page.Title("pick.save_title").AddDialog(_linked ? FileSaveDialog.Card(_ref, _name, FilesUrl(), view.SaveOrigin!, _token, "/") : FileSaveDialog.NotLinked("/"));
}
