using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// The one "choose a file" of every app of the family (decision 886): a field in a form, one dialog behind its button with the sources of the person (this device, the Files app and, through the Files app, Google Drive, decision 889), and the files as chips with a cross.
/// An app writes <see cref="Field"/> in its form and reads what was chosen with the base's <c>PickedFiles.ReadAsync</c> (Base.Web); it builds no dialog, no upload and no source of its own. Without script the field is a plain
/// <c>&lt;input type="file"&gt;</c> (PAGE-01) and posts the files of the device as any form does; the other sources need script.
/// </summary>
public static partial class FilePick
{
    /// <summary>The page that is the dialog (a card, fetched by the field's script), only in an app that sets <c>BaseAppOptions.FilePick</c>.</summary>
    public const string DialogPath = "/base/pick";

    /// <summary>The sandbox of every frame that shows the Files app: its own page with script, forms and the windows it opens (the sign-in), nothing else (no top navigation, no download, no modal).</summary>
    public const string FrameSandbox = "allow-scripts allow-same-origin allow-forms allow-popups allow-popups-to-escape-sandbox";

    /// <summary>The suffix of the hidden fields that carry a file of another source: <c>{name}.pick</c> holds <c>files:{ticket}</c>.</summary>
    public const string PickSuffix = ".pick";

    /// <summary>
    /// The field of a form. <paramref name="name"/> is the name of the file input and the root of the hidden fields (<c>{name}.pick</c>); <paramref name="labelKey"/> is its label (a text key); <paramref name="accept"/> is a comma list of exact types,
    /// extensions or <c>image/*</c> as the input's <c>accept</c> (optional). The form must be <c>multipart/form-data</c>, as for any file input.
    /// </summary>
    public static IComponent Field(string name, string labelKey, bool multiple = true, string accept = "") => new FilePickField(name, labelKey) { Multiple = multiple, Accept = accept };

    /// <summary>
    /// The same field with files the form already has, and, with <paramref name="bare"/>, without its own label and button where script runs, because the button stands elsewhere (a floating window's "File", <see cref="WindowAction.PickField"/>).
    /// Each held file is a chip with a cross and a field <c>{name}.keep</c> that holds its <see cref="HeldFile.Value"/>: the cross takes chip and field away; without script the fields are ticked boxes and the person unticks one.
    /// What the post keeps is <c>form.GetAll(name + ".keep")</c>; the page decides what a missing value means (it must know which files it offered). New picks join the same row of chips.
    /// </summary>
    public static IComponent Field(string name, string labelKey, IReadOnlyList<HeldFile> held, bool multiple = true, string accept = "", bool bare = false) =>
        new FilePickField(name, labelKey) { Multiple = multiple, Accept = accept, Held = held, Bare = bare };

    /// <summary>The suffix of the fields of the held files.</summary>
    public const string KeepSuffix = ".keep";

    /// <summary>The page that is the dialog "Save in Files" (decision 888), and the door the script of that dialog posts to.</summary>
    public const string SaveDialogPath = "/base/pick/save", SavePath = "/base/files/save";

    internal const string SaveNeeds = "files.save";

    /// <summary>
    /// The menu line "Save in Files" of a file the app holds (decision 888): put it in the file's <see cref="Menu"/>. <paramref name="fileRef"/> is the app's own id of the file, the only thing the line carries (no file name goes into an address): the dialog asks
    /// the app's <c>IFileSaveSource</c> for the name and the size. The line is written only in an app that is connected to the Files app with the right <c>files.save</c> and has an <c>IFileSaveSource</c>; elsewhere it is left out
    /// and the page needs no check of its own. With script it opens the save dialog (the dialog host); without script it is a link to that page.
    /// </summary>
    public static MenuItem SaveLine(string fileRef)
    {
        if (fileRef.Length is 0 or > 200 || fileRef.Any(char.IsControl)) throw new ArgumentException("The reference of a file is 1 to 200 characters, none a control character.", nameof(fileRef));
        return MenuItem.Link("pick.save_line", SaveDialogPath + "?ref=" + Uri.EscapeDataString(fileRef), Ic.Folder, dialog: true) with { Needs = SaveNeeds };
    }

    /// <summary>Whether the app offers what a menu line needs; writes what the page needs for it (the script, the frame of the Files app).</summary>
    internal static bool Offers(ref Html h, string needs)
    {
        if (needs != SaveNeeds || h.FilePick?.SaveOrigin is null) return false;
        h.Use("c/FilePick.js"); h.Use("c/Toast.css"); h.UseFilesFrame();
        return true;
    }

    /// <summary>Whether a value has the shape of a ticket or a slot of the Files app: 256 random bits as 43 characters of base64url.</summary>
    public static bool TicketOk(string? value) => value is { Length: 43 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Whether a value may be a field name: a letter, then letters, digits, dash and underscore (at most 40).</summary>
    public static bool NameOk(string? name) => name is { Length: > 0 and <= 40 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Whether a value may be an accept list: exact types, extensions and <c>type/*</c>, comma between, at most 200 characters, nothing else (it travels in an address).</summary>
    public static bool AcceptOk(string? accept) => accept is not null && accept.Length <= 200 && AcceptShape().IsMatch(accept);

    [GeneratedRegex(@"^[A-Za-z0-9.*/+\-, ]*$", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex AcceptShape();
}

/// <summary>A file the form already has: what the post sends back for it, its name and its size in bytes.</summary>
public sealed record HeldFile(string Value, string Name, long Size);

/// <summary>
/// What the file pick can use in this app (decision 886), answered from memory so a component can ask while it writes: the base's own service implements it when the app sets <c>BaseAppOptions.FilePick</c>. An app without it
/// has no view, and <c>FilePick.Field</c> is the plain file input.
/// </summary>
public interface IFilePickView
{
    /// <summary>The dialog page is mapped: the field may show its button.</summary>
    bool Enabled { get; }

    /// <summary>The origin of the Files app this app is connected to with the right <c>files.pick</c> (the one the dialog frames), or null: the source "Files" is not offered.</summary>
    string? PickOrigin { get; }

    /// <summary>The origin of the Files app this app is connected to with the right <c>files.save</c>, or null: the line "Save in Files" is not shown.</summary>
    string? SaveOrigin { get; }

    /// <summary>The id this app has among the apps of the family (<c>AppInfo.Id</c>): the Files app knows the app by it and frames only for its origin.</summary>
    string AppId { get; }
}

/// <summary>The field of <see cref="FilePick.Field"/>: the label, the real file input, the button that opens the dialog and the chips of what was chosen.</summary>
internal sealed class FilePickField(string name, string labelKey) : IComponent
{
    public bool Multiple { get; init; } = true;
    public string Accept { get; init; } = "";
    public IReadOnlyList<HeldFile> Held { get; init; } = [];
    public bool Bare { get; init; }

    private static readonly Attr DataBare = Attr.Data("bare");

    private static readonly Attr DataName = Attr.Data("name"), DataMultiple = Attr.Data("multiple"), DataAccept = Attr.Data("accept"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataRemove = Attr.Data("remove"),
        DataSizeB = Attr.Data("size-b"), DataSizeK = Attr.Data("size-k"), DataSizeM = Attr.Data("size-m"), AcceptAttr = Attr.Of("accept");

    public void Write(ref Html h)
    {
        if (!FilePick.NameOk(name)) throw new ArgumentException("A pick field name is a letter, then letters, digits, dash and underscore (at most 40).", nameof(name));
        if (!FilePick.AcceptOk(Accept)) throw new ArgumentException("The accept list is exact types, extensions and type/*, comma between (at most 200 characters).", nameof(Accept));
        var id = "pick-" + name;
        h.Use("c/FilePick.js"); h.Use("c/Toast.css"); h.Use("c/FilePickChips.css");
        var error = h.Posted?.Error(name);
        FieldFrame.Begin(ref h, error);
        var on = h.FilePick is { Enabled: true };          // an app that did not set BaseAppOptions.FilePick has no dialog page: the field stays the plain input
        h.Open(Tag.BPick); h.Class("pick"u8); h.Set(Attr.Id, id); h.Set(DataName, name); if (Multiple) h.Flag(DataMultiple); if (Accept.Length > 0) h.Set(DataAccept, Accept);
        if (Bare) h.Flag(DataBare);
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataRemove, "drop.remove"); h.AttrT(DataSizeB, "drop.size_b"); h.AttrT(DataSizeK, "drop.size_k"); h.AttrT(DataSizeM, "drop.size_m");
        h.Open(Tag.Label); h.Class("field-label"u8); h.Set(Attr.For, id + "-file"); h.T(labelKey); h.Close(Tag.Label);
        // the real input: what a browser without script posts, and what holds the files of the device with script (the script hides it and fills it through a DataTransfer)
        h.Open(Tag.Input); h.Class("pick-input"u8); h.Set(Attr.Id, id + "-file"); h.Set(Attr.Type, "file"); h.Set(Attr.NameOf, name); if (Multiple) h.Flag(Attr.Multiple); if (Accept.Length > 0) h.Set(AcceptAttr, Accept);
        if (on && h.FilePick is { PickOrigin: not null }) h.UseFilesFrame();
        if (on)
        {
            // the button is a link of the dialog host: it fetches the card of the page /base/pick and shows it (without script the plain input above is what there is, and this link is not shown)
            h.Use("c/DialogHost.js");
            h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Neutral, false, false); h.Class("pick-open"u8); h.Set(Attr.Href, FilePick.DialogPath + "?field=" + id + (Multiple ? "&multiple=1" : "") + (Accept.Length > 0 ? "&accept=" + Uri.EscapeDataString(Accept) : "")); h.Flag(Attr.DataDialog);
            Icon.WriteSmall(ref h, Ic.Paperclip); h.Open(Tag.Span); h.T("pick.choose"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Open(Tag.Ul); h.Class("chips"u8); h.Class("wraps"u8); h.Class("pick-chips"u8); h.Set(Attr.Role, "list"); if (Held.Count == 0) h.Flag(Attr.Hidden);
        var keep = name + FilePick.KeepSuffix;
        var posted = h.Posted is { } state && state.Owns(h.FormId) ? state.ValuesIn(h.FormId, keep, null) : null;
        foreach (var file in Held) Chip(ref h, keep, file, posted is null || posted.Contains(file.Value));
        h.Close(Tag.Ul);
        h.Close(Tag.BPick);
        FieldFrame.End(ref h, id, null, error);
    }

    // a held file: the box carries its value (without script it is what the person unticks), the cross takes the chip and with it the box
    private static void Chip(ref Html h, string keep, HeldFile file, bool on)
    {
        h.Open(Tag.Li); h.Class("chip"u8); h.Class("on"u8); h.Class("list-bar-chip"u8); h.Class("pick-held"u8);
        h.Open(Tag.Label); h.Class("pick-label"u8);
        h.Open(Tag.Input); h.Class("pick-keep"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, keep); h.Set(Attr.Value, file.Value); if (on) h.Flag(Attr.Checked);
        h.Open(Tag.Span); h.Class("pick-name"u8); h.Text(file.Name); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("pick-size"u8); h.Bytes(file.Size); h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Open(Tag.Button); h.Class("chip-x"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "drop.remove", ("name", file.Name)); h.AttrT(Attr.Title, "drop.remove", ("name", file.Name));
        Icon.WriteSmall(ref h, Ic.X);
        h.Close(Tag.Button);
        h.Close(Tag.Li);
    }
}

/// <summary>
/// The body of the dialog "Save in Files" (decision 888): the Files app's own save page in a frame (it shows the file, the name, the folders and has its own "Save here" and "Cancel"). The file's name is not in the frame's address: the script gives it to the Files page when that page says it is ready. With script the page here waits for the slot the Files app sends,
/// posts it to the base's door with the app's id of the file, and says in a toast that the file is saved, with a link that opens it there. Without script there is no frame: it says that script is needed.
/// </summary>
public sealed class FileSaveDialog(string fileRef, string name, string filesUrl, string filesOrigin, string token) : IComponent
{
    private static readonly Attr DataRef = Attr.Data("ref"), DataToken = Attr.Data("token"), DataPost = Attr.Data("post"), DataOrigin = Attr.Data("origin"), DataSrc = Attr.Data("src"), DataSaved = Attr.Data("saved"), DataOpen = Attr.Data("open"),
        DataGone = Attr.Data("gone"), DataTooLarge = Attr.Data("too-large"), DataFailed = Attr.Data("failed"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataName = Attr.Data("name"), Sandboxed = Attr.Of("sandbox");

    public void Write(ref Html h)
    {
        h.Use("c/FilePick.js"); h.Use("c/Toast.css");
        h.Open(Tag.BPickSave); h.Class("pick-dlg"u8); h.Class("stack"u8);
        h.Set(DataRef, fileRef); h.Set(DataName, name); h.Set(DataToken, token); h.Set(DataPost, FilePick.SavePath); h.Set(DataOrigin, filesOrigin); h.Set(DataSrc, filesUrl);
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataSaved, "pick.saved"); h.AttrT(DataOpen, "pick.saved_open"); h.AttrT(DataGone, "pick.save_gone"); h.AttrT(DataTooLarge, "pick.save_too_large"); h.AttrT(DataFailed, "pick.save_failed");
        h.Open(Tag.Iframe); h.Class("pick-frame"u8); h.Set(Sandboxed, FilePick.FrameSandbox); h.AttrT(Attr.Title, "pick.save_title"); h.Close(Tag.Iframe);
        h.Open(Tag.P); h.Class("drop-error"u8); h.Class("line-error"u8); h.Class("pick-error"u8); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); Icon.WriteSmall(ref h, Ic.Alert); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.P);
        h.Close(Tag.BPickSave);
    }

    /// <summary>The dialog as a card: the title, the way back, the frame; the foot is the Files app's.</summary>
    public static DialogCard Card(string fileRef, string name, string filesUrl, string filesOrigin, string token, string closeHref) =>
        new("pick.save_title", closeHref, [new FileSaveDialog(fileRef, name, filesUrl, filesOrigin, token)], [], [], 'm');

    /// <summary>The card for a person who is not connected with the hub: the Files app would take nothing from them, so it is one sentence and no frame.</summary>
    public static DialogCard NotLinked(string closeHref) => new("pick.save_title", closeHref, [new NoAccount()], [], [], 'm');

    private sealed class NoAccount : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.P); h.T("pick.save_no_account"); h.Close(Tag.P); }
    }
}

/// <summary>
/// The body of the dialog (the card the field's script fetches from <see cref="FilePick.DialogPath"/>): the switch of the sources on top, the pane of each, and in the foot "Cancel" and "Attach (n)". The pane of this device is a drop field, the button
/// of the browser's own chooser (on a phone it offers the camera, the photos and the files) and the chosen files as rows with a check box.
/// </summary>
public sealed class FilePickDialog(string fieldId, bool multiple, string accept) : IComponent
{
    /// <summary>The address of the pick page of the Files app (<c>{origin}/pick?app=..&amp;multiple=..&amp;accept=..</c>) and its origin: with both the source "Files" is offered (decision 887). The script sets the frame's address from it, after checking that it is on that origin.</summary>
    public string? FilesUrl { get; init; }

    public string? FilesOrigin { get; init; }

    private static readonly Attr DataField = Attr.Data("field"), DataMultiple = Attr.Data("multiple"), DataAccept = Attr.Data("accept"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataRefused = Attr.Data("refused"), DataChoose = Attr.Data("choose"),
        DataSizeB = Attr.Data("size-b"), DataSizeK = Attr.Data("size-k"), DataSizeM = Attr.Data("size-m"), DataPane = Attr.Data("pane"), DataSrc = Attr.Data("src"), DataOrigin = Attr.Data("origin"), AcceptAttr = Attr.Of("accept"), Sandboxed = Attr.Of("sandbox");

    private static void Source(ref Html h, string value, string icon, string longKey, string shortKey, bool on)
    {
        h.Open(Tag.Label);
        h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, "pick-src"); h.Set(Attr.Value, value); if (on) h.Flag(Attr.Checked);
        h.Open(Tag.Span); Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("pick-long"u8); h.T(longKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("pick-short"u8); h.T(shortKey); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }

    private void Frame(ref Html h, string source, string titleKey, string url)
    {
        h.Open(Tag.Div); h.Class("stack"u8); h.Set(DataPane, source); h.Flag(Attr.Hidden); h.Set(DataOrigin, FilesOrigin!); h.Set(DataSrc, url);
        h.Open(Tag.Iframe); h.Class("pick-frame"u8); h.Set(Sandboxed, FilePick.FrameSandbox); h.AttrT(Attr.Title, titleKey); h.Close(Tag.Iframe);
        h.Close(Tag.Div);
    }

    public void Write(ref Html h)
    {
        if (!FilePick.AcceptOk(accept)) throw new ArgumentException("The accept list is exact types, extensions and type/*, comma between (at most 200 characters).", nameof(accept));
        h.Use("c/FilePick.js"); h.Use("c/Toast.css");
        h.Open(Tag.BPickDlg); h.Class("pick-dlg"u8); h.Class("stack"u8); h.Set(DataField, fieldId); if (multiple) h.Flag(DataMultiple); if (accept.Length > 0) h.Set(DataAccept, accept);
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataRefused, "drop.refused"); h.AttrT(DataChoose, "pick.choose_row"); h.AttrT(DataSizeB, "drop.size_b"); h.AttrT(DataSizeK, "drop.size_k"); h.AttrT(DataSizeM, "drop.size_m");
        var files = FilesUrl is not null && FilesOrigin is not null;
        // the switch of the sources is there only when there is something to switch between: with the device alone the dialog is its pane
        if (files)
        {
            h.Open(Tag.Div); h.Class("mini"u8); h.Class("pick-src"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, "pick.source");
            h.Open(Tag.Span); h.Class("thumb"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
            Source(ref h, "dev", Ic.Laptop, "pick.src_dev", "pick.src_dev_short", true);
            Source(ref h, "files", Ic.Folder, "pick.src_files", "pick.src_files", false);
            Source(ref h, "drive", "cloud", "pick.src_drive", "pick.src_drive_short", false);
            h.Close(Tag.Div);
        }
        // this device
        h.Open(Tag.Div); h.Class("stack"u8); h.Set(DataPane, "dev");
        h.Open(Tag.Div); h.Class("drop"u8); h.Class("pick-drop"u8);
        h.Open(Tag.Span); h.Class("drop-mark"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, "upload"); h.Close(Tag.Span);
        h.Open(Tag.P); h.Class("drop-title"u8); h.T(multiple ? "pick.drop_many" : "pick.drop_one"); h.Close(Tag.P);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, false, false); h.Class("pick-choose"u8); h.Set(Attr.Type, "button");
        Icon.WriteSmall(ref h, Ic.Folder); h.Open(Tag.Span); h.T(multiple ? "pick.choose_many" : "pick.choose_one"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.Input); h.Class("pick-file"u8); h.Set(Attr.Type, "file"); h.Flag(Attr.Hidden); if (multiple) h.Flag(Attr.Multiple); if (accept.Length > 0) h.Set(AcceptAttr, accept);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("drop-error"u8); h.Class("line-error"u8); h.Class("pick-error"u8); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); Icon.WriteSmall(ref h, Ic.Alert); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.P);
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("v-rows"u8); h.Class("pick-list"u8); h.Flag(Attr.Hidden); h.Close(Tag.Ul);
        h.Close(Tag.Div);
        // the Files app: its own page in a frame (it knows the folders and has its own "Attach" and "Cancel"); Google Drive is a second frame of the same page, which the Files app answers with the person's Drive (decision 889).
        // The address of a frame is set by the script when the person first opens its source
        if (files)
        {
            Frame(ref h, "files", "pick.src_files", FilesUrl!);
            Frame(ref h, "drive", "pick.src_drive", FilesUrl + "&source=drive");
        }
        h.Close(Tag.BPickDlg);
    }

    /// <summary>The foot's "Cancel": a button the dialog's script closes the dialog with.</summary>
    internal sealed class Cancel : IComponent
    {
        private static readonly Attr CancelMark = Attr.Data("pick-cancel");

        public void Write(ref Html h)
        {
            h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, false, false); h.Set(Attr.Type, "button"); h.Flag(CancelMark);
            Icon.WriteSmall(ref h, Ic.X); h.Open(Tag.Span); h.T("common.cancel"); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
    }

    /// <summary>The foot's primary button "Attach (n)": it stays off until something is ticked; the script writes the number.</summary>
    internal sealed class Go : IComponent
    {
        private static readonly Attr GoMark = Attr.Data("pick-go");

        public void Write(ref Html h)
        {
            h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, false, false); h.Set(Attr.Type, "button"); h.Flag(GoMark); h.Flag(Attr.Disabled);
            Icon.WriteSmall(ref h, Ic.Paperclip); h.Open(Tag.Span); h.T("pick.attach"); h.Open(Tag.Span); h.Class("pick-go-n"u8); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
    }

    /// <summary>The dialog as a card: the title, the way back (the cross), the body above and the two buttons.</summary>
    public static DialogCard Card(string fieldId, bool multiple, string accept, string closeHref, string? filesUrl = null, string? filesOrigin = null) =>
        new DialogCard("pick.title", closeHref, [new FilePickDialog(fieldId, multiple, accept) { FilesUrl = filesUrl, FilesOrigin = filesOrigin }], [], [new Cancel(), new Go()], 'm');
}
