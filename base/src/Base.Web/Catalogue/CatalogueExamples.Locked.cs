using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The locked frame (decision 869): outside HTML in a frame that can do nothing, its endpoint, and the plain-text variant. The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    /// <summary>Made-up mail HTML that tries everything a mail may try: the frame shows it and does none of it. Only <c>example.com</c> and the documentation range.</summary>
    internal const string LockedSample = "<!doctype html><html><head><title>Invoice</title><style>body{font:16px/1.5 sans-serif;color:#222;margin:1rem}h1{font-size:1.2rem}</style></head><body>"
        + "<h1>Your invoice from Example Shop</h1>"
        + "<p>Hello Mia, thank you for your order. <a href=\"https://example.com/orders/1234\">Open the order</a> or <a href=\"javascript:alert(1)\">this link</a>, which does nothing.</p>"
        + "<p><img src=\"https://example.com/logo.png\" width=\"160\" height=\"40\" alt=\"Example Shop logo\"> <img src=\"data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7\" width=\"40\" height=\"40\" alt=\"inline picture\"></p>"
        + "<script>document.body.innerHTML = 'this never runs'</script><img src=x onerror=\"document.title='this never runs'\">"
        + "<form action=\"https://example.com/collect\"><input name=\"card\" placeholder=\"a form cannot be sent\"><button>Send</button></form>"
        + "<iframe src=\"https://example.com/ad\"></iframe></body></html>";

    [Example("Messages", "Locked frame", "Outside HTML (an HTML mail) in a frame that can do nothing: no script, no form, no origin of its own, and a content policy that the endpoint sends with it. Pictures from outside stay blocked until the person presses the link of the notice (a plain GET, no script). A link opens a new tab and shows its real address at the foot of the frame while it is hovered. The frame has a fixed height and scrolls inside, since only script could grow it. The endpoint is a page that answers with c.File(LockedHtml.Answer(html, LockedHtml.ImagesRequested(request))) after it has checked who may read the HTML; here the endpoint is /base/catalog?locked=sample, which holds made-up mail with a script, a form, a frame and an onerror, all of them inert. Below, the same HTML with pictures allowed, and a mail with only text.", typeof(LockedFrame), typeof(PlainTextBody), Id = "locked-frame")]
    private static IComponent LockedFrameExample()
    {
        // show
        return new El(Tag.Div,
            new LockedFrame("/base/catalog?locked=sample") { LoadImagesHref = "/base/catalog?only=locked-frame" },
            new LockedFrame("/base/catalog?locked=sample") { OutsideImages = true },
            new PlainTextBody("Hello Mia,\n\nthe plan is at https://example.com/plan, see you at 5.\nThis stays text: <script>alert(1)</script> javascript:alert(1)")).Class("stack");
        // end
    }
}
