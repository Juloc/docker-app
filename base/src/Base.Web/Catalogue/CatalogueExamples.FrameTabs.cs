using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The example of pages side by side (<c>FrameTabs</c>). Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "Open pages as tabs", "Pages of this app open side by side, each alive while another is in front: switching loads nothing. The strip stands at the top or the left, the person chooses. Here is what shows without script; the page script starts it.", typeof(FrameTabs))]
    private static IComponent FrameTabsExample()
    {
        // show
        return new FrameTabs(new WorkspaceStart(Workspace.Remote, links: [new WorkspaceLink("/base/catalog", new T("catalog.nav.open"))]) { Sample = true });
        // end
    }
}
