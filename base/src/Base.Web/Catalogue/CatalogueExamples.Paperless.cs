using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The card and the forms of the optional Paperless reader (decision 916), with made-up data. The same rules as in <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c> of the method.</summary>
internal static partial class CatalogueExamples
{
    [Example("Lists", "Paperless card", "One search of the optional Paperless reader (Base.Paperless): the switch is a submit button, so it works without script. Under it the last fetch, how many of how many documents are taken and the failures in words, each with \"try again\". Not connected: a sentence and the way to connect. Here with made-up data.", typeof(PaperlessCard))]
    private static IComponent PaperlessCardExample()
    {
        // show
        return new El(Tag.Div,
            new PaperlessCard("receipt", "catalog.paperless.receipts")
            {
                Connected = true, Enabled = true, LastRunAt = new DateTimeOffset(2026, 12, 22, 11, 0, 0, TimeSpan.Zero), LastNew = 3, Seen = 814, Taken = 812,
                Failures = [new(17, "Receipt from the corner shop (made up)", "paperless.consumer_failed"), new(21, "Scan 0042 (made up)", "paperless.not_a_document")],
                SwitchAction = Catalogue.Here(), RetryAction = Catalogue.Here(), ConnectHref = "/base/catalog?only=paperless-forms",
            },
            new PaperlessCard("payslip", "catalog.paperless.payslips") { SwitchAction = Catalogue.Here(), RetryAction = Catalogue.Here(), ConnectHref = "/base/catalog?only=paperless-forms" }).Class("stack");
        // end
    }

    [Example("Forms", "Paperless forms", "The connect form of the Paperless reader (the token is never written back) and the search form with its preview. Both are ordinary forms that work without script. Here with made-up finds.", typeof(PaperlessConnectForm), typeof(PaperlessSearchForm))]
    private static IComponent PaperlessFormsExample()
    {
        // show
        return new El(Tag.Div,
            new PaperlessConnectForm(FormState.Empty, Catalogue.Here(), hasToken: true),
            new PaperlessSearchForm(FormState.Empty, Catalogue.Here(), "receipt", "catalog.paperless.receipts", "receipt|invoice", "", enabled: true)
            {
                Preview = [new("Receipt", "Corner shop, milk and bread", new DateOnly(2026, 12, 19), AlreadyHere: true), new("Invoice", "Hardware store", new DateOnly(2026, 12, 21), AlreadyHere: false)],
                PreviewCount = 214,
            }).Class("stack");
        // end
    }
}
