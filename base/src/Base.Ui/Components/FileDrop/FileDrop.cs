using Base.Service;

namespace Base.Ui;

/// <summary>
/// A file drop (<c>fileDrop()</c> of 0.x): a real <c>&lt;input type="file"&gt;</c> in a real form (<c>multipart/form-data</c>, the session's token as the first field), so it works without script: the browser's own control, a
/// button that sends. With script (<c>FileDrop.js</c>) the control becomes the look of 0.x: a dashed field you can drop files on (it lights up while you drag over it), a button that opens the chooser, the list of the
/// chosen files with their sizes and a button to remove each, and a file that does not match <see cref="Accept"/> is refused in words. The chosen files stay in the real input, so the form sends them as usual.
/// <b>What an upload endpoint needs</b> (this component only draws the control): the page that takes the post must say how large a body it takes (<c>[Page(..., MaxBody = ...)]</c>; the default is 64 KiB, which is
/// enough for no file) and read the files from <c>c.Request.Form.Files</c> (<c>FormData</c> holds only the text fields); it must check size, name and type itself (SEC-04 is satisfied by the token field of this form,
/// which comes first, but a file's name and content type come from the client), store the file outside the files it serves, and answer with a redirect like any form.
/// </summary>
/// <param name="action">The page that takes the post.</param>
/// <param name="name">The name of the field the files are sent under.</param>
public sealed class FileDrop(string action, string name) : IComponent
{
    /// <summary>The big line (a text key).</summary>
    public string TitleKey { get; init; } = "drop.title";

    /// <summary>A quiet line under it (the formats): a text key; none when null.</summary>
    public string? HintKey { get; init; }

    /// <summary>As the input's <c>accept</c> (<c>.csv,.txt</c>, <c>image/*</c>); a file that does not match is refused by the browser's chooser and by the script's drop.</summary>
    public string Accept { get; init; } = "";

    public bool Multiple { get; init; }

    /// <summary>
    /// The input's <c>capture</c> attribute: <c>"environment"</c> (the back camera) or <c>"user"</c> (the front one) makes a phone open its camera for a picture instead of the file chooser; null (the default) writes none.
    /// Any other word is refused. Give it with <c>Accept = "image/*"</c> (or <c>video/*</c>); a screen without a camera shows the usual chooser.
    /// </summary>
    public string? Capture { get; init; }

    /// <summary>
    /// Choose a folder (<c>webkitdirectory</c>): every file of it is sent, and the browser puts the file's path inside the folder (<c>site/css/a.css</c>) into its name. The page reads them with
    /// <see cref="UploadPaths.Read"/>, which refuses a path that leaves the folder. Implies several files; dropping a folder on this field is not supported (the chooser is); <see cref="FilesAndFolder"/> takes a dropped folder.
    /// </summary>
    public bool Folder { get; init; }

    /// <summary>
    /// One box for both: two choose buttons ("choose files", "choose folder"; two real inputs under the same field name, the second with <c>webkitdirectory</c>) and, with script, a drop that takes files and folders alike (a dropped
    /// folder is walked, every file arrives with its path inside the folder, like <see cref="Folder"/>). Read the files with <see cref="UploadPaths.Read"/>: a plain file has its name as path, a file of a folder its relative path.
    /// Implies several files; <see cref="Folder"/> and <see cref="Multiple"/> are not needed with it. Without script both inputs post natively.
    /// </summary>
    public bool FilesAndFolder { get; init; }

    /// <summary>
    /// Also one <c>.zip</c> instead of files: it is added to <see cref="Accept"/>, chosen in the ordinary file field (also without script) and named in a hint line of its own. The page takes it with
    /// <see cref="ZipFiles.In"/> and <see cref="ZipFiles.OpenAsync"/>. A box that only chooses a folder has no field for it: use <see cref="FilesAndFolder"/>.
    /// </summary>
    public bool Zip { get; init; }

    /// <summary>With script the form is sent as soon as files are chosen or dropped, and the send button is hidden. Without script the button stays and works.</summary>
    public bool SendOnChoose { get; init; }

    /// <summary>The label of the sending button (a text key).</summary>
    public string SubmitKey { get; init; } = "drop.upload";

    /// <summary>Hidden fields that travel with the post, written after the token and BEFORE the file (an upload door that streams reads them first): the app's owner key, where to return to (the file part, decision 407).</summary>
    public IReadOnlyList<(string Name, string Value)> Hidden { get; init; } = [];

    /// <summary>The id of the input on its page (the label is tied to it); two drops on one page need two.</summary>
    public string Id { get; init; } = "drop";

    private static readonly Attr Enctype = Attr.Of("enctype"), AcceptAttr = Attr.Of("accept"), CaptureAttr = Attr.Of("capture"), MultipleAttr = Attr.Of("multiple"), DirectoryAttr = Attr.Of("webkitdirectory"), DataFolder = Attr.Data("folder"), DataBoth = Attr.Data("both"), DataAuto = Attr.Data("auto"), DataRefused = Attr.Data("refused"), DataRemove = Attr.Data("remove"),
        DataAccept = Attr.Data("accept"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataMultiple = Attr.Data("multiple"), DataSize = Attr.Data("size-b"), DataSizeK = Attr.Data("size-k"), DataSizeM = Attr.Data("size-m");

    public void Write(ref Html h)
    {
        if (Capture is not null and not ("environment" or "user")) throw new ArgumentException("Capture is null, \"environment\" or \"user\".", nameof(Capture));
        if (Zip && Folder && !FilesAndFolder) throw new ArgumentException("A folder chooser takes no ZIP: use FilesAndFolder.", nameof(Zip));
        h.Use("c/FileDrop.js");
        var accept = Zip && Accept.Length > 0 ? Accept + ",.zip" : Accept;
        var multiple = Multiple || Folder || FilesAndFolder;
        var titleKey = TitleKey != "drop.title" ? TitleKey : FilesAndFolder ? "drop.title_both" : Folder ? "drop.title_folder" : TitleKey;
        h.Open(Tag.Form); h.Class("drop-form"u8); h.Set(Attr.Method, "post"); h.Set(Attr.Action, action); h.Set(Enctype, "multipart/form-data");
        // the token comes first: the server can refuse a post before it reads a file
        if (h.FormToken is { } token) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, RequestChecks.TokenField); h.Set(Attr.Value, token); }
        foreach (var (hiddenName, hiddenValue) in Hidden) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, hiddenName); h.Set(Attr.Value, hiddenValue); }
        h.Open(Tag.BDrop); h.Class("drop"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, titleKey);
        h.AttrT(DataRefused, "drop.refused"); h.AttrT(DataRemove, "drop.remove"); h.AttrT(DataSize, "drop.size_b"); h.AttrT(DataSizeK, "drop.size_k"); h.AttrT(DataSizeM, "drop.size_m");
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        if (accept.Length > 0) h.Set(DataAccept, accept);
        if (multiple) h.Flag(DataMultiple);
        if (Folder && !FilesAndFolder) h.Flag(DataFolder);
        if (FilesAndFolder) h.Flag(DataBoth);
        if (SendOnChoose) h.Flag(DataAuto);
        h.Open(Tag.Span); h.Class("drop-mark"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, "upload"); h.Close(Tag.Span);
        h.Open(Tag.P); h.Class("drop-title"u8); h.T(titleKey); h.Close(Tag.P);
        if (HintKey is not null) { h.Open(Tag.P); h.Class("drop-hint"u8); h.T(HintKey); h.Close(Tag.P); }
        if (Zip) { h.Open(Tag.P); h.Class("drop-hint"u8); h.T("drop.zip_hint"); h.Close(Tag.P); }
        // with script the label is the button (it opens the chooser by itself); without script the input shows as the browser draws it (FileDrop.css)
        h.Open(Tag.Label); h.Class("btn"u8); h.Class("go"u8); h.Class("drop-pick"u8); h.Set(Attr.For, Id);
        Icon.WriteSmall(ref h, "upload"); h.Open(Tag.Span); h.T(FilesAndFolder ? "drop.choose_many" : Folder ? "drop.choose_folder" : multiple ? "drop.choose_many" : "drop.choose"); h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Open(Tag.Input); h.Class("drop-input"u8); h.Set(Attr.Id, Id); h.Set(Attr.Type, "file"); h.Set(Attr.NameOf, name);
        if (accept.Length > 0) h.Set(AcceptAttr, accept);
        if (Capture is not null) h.Set(CaptureAttr, Capture);
        if (multiple) h.Flag(MultipleAttr);
        if (Folder && !FilesAndFolder) h.Flag(DirectoryAttr);
        if (FilesAndFolder)
        {
            // the second chooser: a folder, under the same field name (the browser puts each file's path inside the folder into its name, as Folder does)
            h.Open(Tag.Label); h.Class("btn"u8); h.Class("go"u8); h.Class("drop-pick"u8); h.Class("drop-pick-folder"u8); h.Set(Attr.For, Id + "-folder");
            Icon.WriteSmall(ref h, "upload"); h.Open(Tag.Span); h.T("drop.choose_folder"); h.Close(Tag.Span);
            h.Close(Tag.Label);
            h.Open(Tag.Input); h.Class("drop-input"u8); h.Class("drop-input-folder"u8); h.Set(Attr.Id, Id + "-folder"); h.Set(Attr.Type, "file"); h.Set(Attr.NameOf, name);
            if (accept.Length > 0) h.Set(AcceptAttr, accept);
            h.Flag(MultipleAttr); h.Flag(DirectoryAttr);
        }
        h.Open(Tag.Ul); h.Class("drop-files"u8); h.Flag(Attr.Hidden); h.Close(Tag.Ul);
        h.Open(Tag.P); h.Class("drop-error"u8); h.Class("line-error"u8); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden); Icon.WriteSmall(ref h, Ic.Alert); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.P);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("drop-send"u8); h.Set(Attr.Type, "submit"); h.T(SubmitKey); h.Close(Tag.Button);
        h.Close(Tag.BDrop);
        h.Close(Tag.Form);
    }
}
