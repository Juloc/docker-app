using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the views of a session and of the start with pictures (decision 972). Everything shown is made up. Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Building blocks", "Session bar", "The flat row over a remote picture or a terminal, with its menu: a sign and a word per menu. The app's script builds the elements, the part is their look; here a standing example.", typeof(SessionBar), Wide = true)]
    private static IComponent SessionBarExample()
    {
        // show
        return new SessionBar { Sample = true };
        // end
    }

    [Example("Building blocks", "Session on a phone", "The one row of keys at the bottom edge of a phone and the sheet directly above it, here with the machines as two columns of pictures. The app's script builds the elements, the part is their look.", typeof(SessionPhone), Wide = true)]
    private static IComponent SessionPhoneExample()
    {
        // show
        return new SessionPhone { Sample = true };
        // end
    }

    [Example("Building blocks", "Start tiles", "A start of things one opens, each with its last picture: the first one large with a key to go on, the others beside it; on a phone rows below. A right click or the dots hold a tile's menu.", typeof(StartTiles), typeof(StartTile), Wide = true)]
    private static IComponent StartTilesExample()
    {
        // show
        Menu More() => new("catalog.nav.open", MenuItem.Link("catalog.nav.open", "/base/catalog"));
        return new StartTiles(
            [new StartTile("/base/catalog", "Test-Desktop", new ServerMark("01", "Test-Desktop", "monitor"), More()) { LineKey = "catalog.nav.open" },
             new StartTile("/base/catalog", "Test-Shell", new ServerMark("02", "Test-Shell", "terminal"), More()) { LineKey = "catalog.nav.open" }],
            "catalog.nav.open");
        // end
    }

    [Example("Actions", "Form keys", "The row of keys under a card or a form for keys that stand on their own.", typeof(FormActions))]
    private static IComponent FormActionsExample()
    {
        // show
        return new FormActions(Button.Primary("common.save", Ic.Check));
        // end
    }
}

internal static partial class CatalogueExamples
{
    [Example("Building blocks", "Session files", "This device beside the computer: folders and files, what is on its way and what arrived, and the keys that send. The app's script builds the elements, the part is their look; here one side.", typeof(SessionFiles), Wide = true)]
    private static IComponent SessionFilesExample()
    {
        // show
        return new SessionFiles { Sample = true };
        // end
    }

    [Example("Building blocks", "Session clipboard", "What was copied, with a pin and what can be done with an entry. The app's script builds the elements, the part is their look.", typeof(SessionClipboard), Wide = true)]
    private static IComponent SessionClipboardExample()
    {
        // show
        return new SessionClipboard { Sample = true };
        // end
    }
}
