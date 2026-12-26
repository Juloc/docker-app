using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the mark of a machine (decision 963). Everything shown is made up. Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Icons and marks", "Server marks", "The mark of a machine a person keeps several of: a category colour and a label of two characters, both made from the id and the name unless the person chose them, and a sign for terminal or desktop. ServerMark.js draws the same in the browser. The same Table with Variant = ListVariant.Tiles shows such rows as tiles.", typeof(ServerMark))]
    private static IComponent ServerMarkExample()
    {
        // show
        return new El(Tag.Div,
            new ServerMark("01", "Test-Desktop", "monitor"),
            new ServerMark("02", "nas", "terminal") { Colour = 2 },
            new ServerMark("03", "Web server", "terminal") { Label = "WS", Small = true }).Class("cluster");
        // end
    }
}
