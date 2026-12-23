using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the parts of an app of documents (<c>DocGrid</c>, <c>DocFolder</c>, <c>DocBeside</c>, the marks of <c>DocView</c>). Everything shown is made up. Same rules as <c>CatalogueExamples.cs</c>: the C# shown is the text between <c>// show</c> and <c>// end</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Icons and marks", "Document tiles", "Documents as whole A4 pages (210:297, so nothing jumps) with their facts under them: two on a phone, about 188 px wide on a laptop, about 236 px from 1600 px. The title (it wraps and is not cut), at most two muted lines, a badge, from 2 pages a label on the picture and, after a search, a quoted snippet with the words marked. A long receipt is shown whole; without a picture, or when it cannot be loaded, a quiet card with the file icon. The whole tile is one link. No script.", typeof(DocGrid), typeof(DocTile), typeof(DocHit), Wide = true)]
    private static IComponent DocGridExample()
    {
        // show
        return new DocGrid(
            new DocTile("/base/catalog", "Invoice, furniture shop") { Picture = "/base/catalog/sample/doc-1.svg", Lines = ["Moebelhaus Eiche (made up)", "3 December"], Pages = 3, Tag = Badge.Wait("catalog.docs.due") },
            new DocTile("/base/catalog", "Market receipt") { Picture = "/base/catalog/sample/receipt-1.svg", Lines = ["Markt Sonnenhof (made up)", "1 December"], Tag = Badge.Ok("catalog.docs.paid") },
            new DocTile("/base/catalog", "Delivery note") { Picture = "/base/catalog/sample/doc-2.svg", Lines = ["Moebelhaus Eiche (made up)", "28 November"], Hit = new DocHit("1 Regal Eiche, 1 Tisch rund, Ware erhalten", "eiche", "tisch") },
            new DocTile("/base/catalog", "Annual statement of the household contents insurance with all changes to the tariff and Hausratversicherungsbedingungen") { Lines = ["No picture yet", "20 November"] });
        // end
    }

    [Example("Icons and marks", "Document folders", "A folder of documents per sender: up to two first pages as a stack (the second turned behind), the name, at most two muted lines and a badge; the whole card is one link. At least 290 px wide (360 px from 1600 px), one column on a phone. A missing picture is a quiet page with the file icon. No script.", typeof(DocFolders), typeof(DocFolder), Wide = true)]
    private static IComponent DocFoldersExample()
    {
        // show
        return new DocFolders(
            new DocFolder("/base/catalog", "Moebelhaus Eiche") { Pictures = ["/base/catalog/sample/doc-1.svg", "/base/catalog/sample/doc-2.svg"], Lines = ["12 documents", "last on 3 December"], Tag = Badge.Wait("catalog.docs.due") },
            new DocFolder("/base/catalog", "Markt Sonnenhof") { Pictures = ["/base/catalog/sample/receipt-1.svg"], Lines = ["4 documents", "last on 1 December"] },
            new DocFolder("/base/catalog", "Versicherungsgemeinschaft Hausratversicherungsbedingungen and household contents of the whole family") { Lines = ["1 document", "no picture yet"] });
        // end
    }

    [Example("Icons and marks", "Document cards", "Documents that wait, as cards: the whole first page at the top left (about 82 px wide on a phone, 148 px on a laptop, 250 px from 1600 px), beside it the title, one badge, at most six facts and a muted note, at the bottom at most three actions in one row (on a phone across the card). One column on a phone, about 430 px a card on a laptop, 620 px from 1600 px; the cards of a row are equally high. The picture and the title are links, the card is not. No script.", typeof(DocCards), typeof(DocCard), Wide = true)]
    private static IComponent DocCardsExample()
    {
        // show
        return new DocCards(
            new DocCard("/base/catalog", "Invoice, furniture shop")
            {
                Picture = "/base/catalog/sample/doc-1.svg",
                Tag = Badge.Ok("catalog.docs.sure"),
                Facts = [("catalog.docs.from", "Moebelhaus Eiche (made up)"), ("catalog.docs.date", "3 December"), ("catalog.docs.amount", "385,00")],
                Actions = [new PostButton("/base/catalog", "catalog.docs.confirm") { Kind = ButtonKind.Primary }, new LinkButton("/base/catalog", "catalog.docs.change") { Mini = true }],
            },
            new DocCard("/base/catalog", "Annual statement of the household contents insurance with all changes to the tariff and Hausratversicherungsbedingungen")
            {
                Picture = "/base/catalog/sample/receipt-1.svg",
                Tag = Badge.Wait("catalog.docs.unsure"),
                Facts = [("catalog.docs.from", "Versicherungsgemeinschaft Hausratversicherungsbedingungen (made up)"), ("catalog.docs.date", "20 November")],
                Actions = [new PostButton("/base/catalog", "catalog.docs.confirm") { Kind = ButtonKind.Primary }, new LinkButton("/base/catalog", "catalog.docs.change") { Mini = true }, new PostButton("/base/catalog", "catalog.docs.discard")],
            },
            new DocCard("/base/catalog", "Scan 0007")
            {
                Note = "The page is too dark to read (made up).",
                Actions = [new LinkButton("/base/catalog", "catalog.docs.change") { Mini = true }],
            });
        // end
    }

    [Example("Frame", "Document beside its facts, with the waiting list", "The same as below with Rail: from 1600 px of window a list of the waiting documents stands at the left (300 px, scrolls by itself), the current one raised with aria-current, then the facts (520 px) and the document, which opens at page 2 (Current). Below 1600 px the list is not there. No script.", typeof(DocRail), typeof(DocRailItem), Wide = true)]
    private static IComponent DocRailExample()
    {
        // show
        return new DocBeside(
            new Card("catalog.docs.state", new Facts(
                ("catalog.docs.from", new Text("Moebelhaus Eiche (made up)")),
                ("catalog.docs.date", new Text("3 December")))),
            new DocView("doc-rail", "Invoice (made up)", [new DocPage("/base/catalog/sample/doc-1.svg", 600, 849), new DocPage("/base/catalog/sample/doc-2.svg", 600, 849)]) { Current = 2 })
        {
            Rail = new DocRail("catalog.docs.waiting",
                new DocRailItem("/base/catalog", "Invoice, furniture shop") { Picture = "/base/catalog/sample/doc-1.svg", Line = "Moebelhaus Eiche (made up)", Current = true },
                new DocRailItem("/base/catalog", "Annual statement of the household contents insurance with all changes to the tariff") { Picture = "/base/catalog/sample/doc-2.svg", Line = "Versicherungsgemeinschaft Hausratversicherungsbedingungen (made up)" },
                new DocRailItem("/base/catalog", "Scan 0007") { Line = "Sender missing" }),
        };
        // end
    }

    [Example("Frame", "Document beside its facts", "The page of one document: from 900 px of window the facts at the left (320 px or more, 480 px from 1600 px) and the document at the right, staying in view while the facts scroll, as high as the window lets it above the action pill; a document view scrolls its pages inside that height. On a phone the document first (at most 62 % of the window), then the facts. It holds any two parts. No script.", typeof(DocBeside), Wide = true)]
    private static IComponent DocBesideExample()
    {
        // show
        return new DocBeside(
            new Card(null, new Facts(
                ("catalog.docs.from", new Text("Moebelhaus Eiche (made up)")),
                ("catalog.docs.date", new Text("3 December")),
                ("catalog.docs.state", Badge.Wait("catalog.docs.due")))),
            new DocView("doc-beside", "Invoice (made up)", [new DocPage("/base/catalog/sample/doc-1.svg", 600, 849), new DocPage("/base/catalog/sample/doc-2.svg", 600, 849)]));
        // end
    }

    [Example("Icons and marks", "Document view with marks", "The same document view with marked places (a soft tint of the accent that moves with the zoom) and two whole pages side by side where the box is wide enough (Beside). A control anywhere on the page with data-doc-mark=\"key\" makes its mark stronger while it has the pointer or the focus; without script the marks are simply shown.", typeof(DocView), typeof(DocMark), Wide = true)]
    private static IComponent DocViewMarksExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Div,
                new El(Tag.Button, new Text("Total 385,00")).Class("btn").Set(Attr.Type, "button").Set(Attr.Data("doc-mark"), "total"),
                new El(Tag.Button, new Text("Number 0001")).Class("btn").Set(Attr.Type, "button").Set(Attr.Data("doc-mark"), "number")).Class("cluster"),
            new DocView("doc-marks", "Invoice (made up)", [new DocPage("/base/catalog/sample/doc-1.svg", 600, 849), new DocPage("/base/catalog/sample/doc-2.svg", 600, 849)])
            {
                Marks = [new DocMark(1, 0.08f, 0.05f, 0.5f, 0.045f, "number"), new DocMark(1, 0.08f, 0.345f, 0.62f, 0.045f, "total")],
                Beside = true,
            }).Class("stack");
        // end
    }
}
