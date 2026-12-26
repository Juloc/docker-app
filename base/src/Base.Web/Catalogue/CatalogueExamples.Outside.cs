using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the connect of an outside account (decision 1054). The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Actions", "Connect an outside account", "The button that connects Google (decision 1054): the form of POST /outside/{provider}/connect. In a frame of a desk and in an installed app a press opens a window of its own (OutsideWindow), whose way back ends on the small page of OutsideWindowDone; that page says one fixed word and closes, and this page goes on to the app's landing page. In a browser tab and without script the form posts in place. OutsideWindowDone is shown only on that page, never here, because it closes its window.", typeof(OutsideConnectForm), typeof(OutsideWindow), typeof(OutsideWindowDone))]
    private static IComponent OutsideConnectExample()
    {
        // show
        return new OutsideConnectForm("google", "catalog.btn.primary");
        // end
    }

    [Example("Actions", "Finish a connect", "The last step of a connect on the app's landing page (decision 1054): it presses its own button, a post with the session's token, and says from then on that the account is being connected; while it waits for a press it says \"almost done\", and without script it is one big button. After a post (a finish that failed) nothing starts by itself. Paused here, so this page does not leave.", typeof(OutsideFinish))]
    private static IComponent OutsideFinishExample()
    {
        // show
        return new OutsideFinish(Here) { Paused = true };
        // end
    }

    [Example("Messages", "What is missing to connect", "One sentence and one key for what stands before a connect (decision 1054, ReadOutsideWay): the right at the hub (the key to allow it for who holds the settings, else the word to ask them), a hub that gives no client (a link to it), no set up at all (the guide), or a Google API that is still off (decision 1058: the key to Google for who holds the settings, and a key to try again). Nothing when all is there.", typeof(OutsideMissing), typeof(OutsideWay), typeof(OutsideWayKind))]
    private static IComponent OutsideMissingExample()
    {
        // show
        return new El(Tag.Div,
            new OutsideMissing(new OutsideWay(OutsideWayKind.NeedsHubRight, MayAllow: true), "google"),
            new OutsideMissing(new OutsideWay(OutsideWayKind.NeedsHubRight, MayAllow: true) { App = "Notes" }, OutsideMissing.Ai),
            new OutsideMissing(new OutsideWay(OutsideWayKind.HubHasNone, MayAllow: false, "Hub", "https://hub.example.com"), "google"),
            new OutsideMissing(new OutsideWay(OutsideWayKind.ApiOff, MayAllow: true) { ApiNameKey = GoogleApis.Drive.NameKey, EnableUrl = GoogleApis.EnableUrl(GoogleApis.Drive) }, "google")).Class("stack");
        // end
    }
}
