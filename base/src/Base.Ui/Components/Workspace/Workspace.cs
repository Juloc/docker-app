namespace Base.Ui;

/// <summary>
/// The four things that are script by nature (PAGE-01, the workspace exception of decision 389): an app's desktop, a remote picture, a terminal and a file explorer. There are no others; a page that shows one names it in its
/// <see cref="PageAttribute.Workspace"/>. The values start at 1: zero is "no workspace", what every other page is.
/// </summary>
public enum Workspace
{
    Desktop = 1,
    Remote = 2,
    Terminal = 3,
    Files = 4,
}

/// <summary>A way out of a workspace's first state: a link of this server, or (for an app of the desktop) the address of another app, which opens in its own tab.</summary>
public sealed record WorkspaceLink(string Href, IComponent Label, bool NewTab = false);

/// <summary>The links of a workspace's first state as a plain list (every address is checked as every address is).</summary>
public sealed class WorkspaceLinks(IReadOnlyList<WorkspaceLink> links) : IComponent
{
    public void Write(ref Html h)
    {
        if (links.Count == 0) return;
        h.Open(Tag.Ul); h.Class("ws-links"u8);
        foreach (var link in links)
        {
            h.Open(Tag.Li);
            h.Open(Tag.A); h.Set(Attr.Href, link.Href); if (link.NewTab) h.NewTab();
            link.Label.Write(ref h);
            h.Close(Tag.A);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}

/// <summary>
/// The first state of a workspace, what the server writes and what shows without script (PAGE-01): the desktop shows <paramref name="content"/> (its app grid, or <see cref="WorkspaceLinks"/>), the other three a notice that
/// they need script and the <paramref name="links"/> to the server pages around them. The page must name this workspace in its attribute, or it is a fault of the code (the answer is an error): only the four may need script.
/// </summary>
public sealed class WorkspaceStart(Workspace workspace, IComponent? content = null, IReadOnlyList<WorkspaceLink>? links = null) : IComponent
{
    /// <summary>Only for the catalogue, which shows the first state on a page that is no workspace: the page is not asked to name it.</summary>
    public bool Sample { get; init; }

    private static readonly Attr DataWorkspace = Attr.Data("workspace");

    public void Write(ref Html h)
    {
        if (!Sample) h.UseWorkspace(workspace);
        h.Open(Tag.Section); h.Class("workspace"u8); h.Set(DataWorkspace, Name(workspace));
        if (workspace == Workspace.Desktop)
        {
            (content ?? throw new ArgumentException("The desktop's first state is its app grid or its links.", nameof(content))).Write(ref h);
            if (links is { Count: > 0 }) new WorkspaceLinks(links).Write(ref h);
        }
        else
        {
            new Notice("", new T("workspace." + Name(workspace) + ".needs")).Write(ref h);
            new WorkspaceLinks(links ?? []).Write(ref h);
        }
        h.Close(Tag.Section);
    }

    /// <summary>The name of a workspace as the address of the head and the attribute write it.</summary>
    internal static string Name(Workspace workspace) => workspace.ToString().ToLowerInvariant();
}
