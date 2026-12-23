using Base.Service;
using HtmlTag = Base.Ui.Tag;

namespace Base.Ui;

/// <summary>The cards of a list of folders (the senders of documents) in columns, at least 290 px wide, 360 px from 1600 px of window; one column on a phone. <c>new DocFolders(folders)</c>. Works without script.</summary>
public sealed class DocFolders(params DocFolder[] folders) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use(DocFolder.Css);
        h.Open(HtmlTag.Div); h.Class("doc-folders"u8);
        foreach (var folder in folders) folder.Write(ref h);
        h.Close(HtmlTag.Div);
    }
}

/// <summary>
/// A folder of documents in a <see cref="DocFolders"/> grid: up to two first pages as a stack (the second turned behind), the name, at most two muted lines and a <see cref="Badge"/>. The whole card is one link.
/// A picture that is missing or cannot be loaded is a quiet page with the file icon, as on a <see cref="DocTile"/>. The name and the lines are data and written encoded; <paramref name="href"/> and <see cref="Pictures"/> are paths of THIS server (KIT-04).
/// </summary>
public sealed class DocFolder(string href, string name) : IComponent
{
    internal const string Css = "c/DocFolder.css";
    private readonly string _href = RequestChecks.IsLocalPath(href) ? href : throw new ArgumentException("A folder leads to a path of this server.", nameof(href));
    private string[] _pictures = [];
    private string[] _lines = [];

    /// <summary>The pictures of the first pages (paths of this server), the front one first; at most two. None: one blank page with the file icon.</summary>
    public string[] Pictures
    {
        get => _pictures;
        init
        {
            if (value.Length > 2) throw new ArgumentException("A folder shows at most two pages.", nameof(Pictures));
            foreach (var p in value) DocTile.OwnPicture(p ?? throw new ArgumentException("A picture is a path of this server (KIT-04).", nameof(Pictures)));
            _pictures = value;
        }
    }

    /// <summary>At most two short muted lines under the name, each cut to one line.</summary>
    public string[] Lines { get => _lines; init => _lines = DocTile.CheckLines(value); }

    /// <summary>One badge under the lines; null for none.</summary>
    public Badge? Tag { get; init; }

    public void Write(ref Html h)
    {
        h.Use(Css);
        h.Open(HtmlTag.A); h.Class("card"u8); h.Class("doc-folder"u8); h.Set(Attr.Href, _href);
        h.Open(HtmlTag.Span); h.Class("doc-stack"u8);
        h.Open(HtmlTag.BPage); h.Class("doc-leaf"u8); h.Class("back"u8); if (_pictures.Length > 1) DocTile.Page(ref h, _pictures[1]); h.Close(HtmlTag.BPage);
        h.Open(HtmlTag.BPage); h.Class("doc-leaf"u8); DocTile.Page(ref h, _pictures.Length > 0 ? _pictures[0] : null); h.Close(HtmlTag.BPage);
        h.Close(HtmlTag.Span);
        h.Open(HtmlTag.Span); h.Class("doc-ft"u8);
        h.Open(HtmlTag.Span); h.Class("doc-t"u8); h.Text(name); h.Close(HtmlTag.Span);
        DocTile.MutedLines(ref h, _lines);
        Tag?.Write(ref h);
        h.Close(HtmlTag.Span);
        h.Close(HtmlTag.A);
    }
}
