using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The two forms of the small parts side by side (decision 984): form A, the default, on the left and form B on the right. An app says its default once (<c>Look.Forms</c>), a part may name its own (<c>Form</c>).</summary>
internal static partial class CatalogueExamples
{
    private static IComponent Both(Func<PartForm, IComponent> make) =>
        new PanelRow((1, new Card("catalog.sf.a", make(PartForm.A))), (1, new Card("catalog.sf.b", make(PartForm.B))));

    private static IComponent FormRow(string titleKey, string subKey, IComponent end) =>
        new El(Tag.Li, new El(Tag.Div,
            new El(Tag.Div, new El(Tag.Span, new T(titleKey)).Class("rn"), new El(Tag.Span, new T(subKey)).Class("rm")).Class("g"),
            end).Class("row"));

    [Example("Actions", "Forms of the post button", "A button on a row in form A (the usual white key) and form B (a tinted key, the colour says what happens; on a phone under its row at full width).", typeof(PostButton), typeof(PartForm), typeof(PartForms), Wide = true)]
    private static IComponent PostButtonFormsExample() =>
        // show
        Both(form => new El(Tag.Ul,
            FormRow("catalog.sf.backup", "catalog.sf.paused", new PostButton(Here, "catalog.postbutton.resume") { Form = form, Tint = ButtonTint.Ok, IconName = "play" }),
            FormRow("catalog.sf.share", "catalog.sf.until", new PostButton(Here, "catalog.postbutton.take_back") { Form = form, IconName = Ic.Refresh }),
            FormRow("catalog.sf.device", "catalog.sf.last", new PostButton(Here, "catalog.postbutton.forget") { Form = form, Kind = ButtonKind.QuietDanger, IconName = Ic.Trash })).Class("list"));
        // end

    [Example("Actions", "Forms of the quiet link", "The second way under a main button: form A the white secondary key, as wide as the main button; form B a row with a tile and an arrow, the question above and the way below.", typeof(QuietLink), typeof(PartForm), Wide = true)]
    private static IComponent QuietLinkFormsExample() =>
        // show
        Both(form => new El(Tag.Div,
            new Button("catalog.sf.passkey", ButtonKind.Primary) { IconName = Ic.Key, Wide = true },
            new QuietLink("/base/catalog", "catalog.sf.code") { Form = form, IconName = Ic.Lock, QuestionKey = "catalog.sf.no_passkey" }).Class("stack"));
        // end

    [Example("Actions", "Forms of the speak button", "Read aloud in form A (a round white key, filled while it speaks) and form B (the word itself is the key, small bars while it speaks).", typeof(SpeakButton), typeof(PartForm), Wide = true)]
    private static IComponent SpeakFormsExample() =>
        // show
        Both(form => new El(Tag.Div,
            new SpeakButton("selamat pagi", "id-ID") { Form = form },
            new SpeakButton("terima kasih", "id-ID") { Form = form }).Class("cluster"));
        // end

    [Example("Forms", "Forms of the copy text", "Text to copy in form A (a round set-in field with a round key) and form B (the text above, the key with its word at full width).", typeof(CopyText), typeof(PartForm), Wide = true)]
    private static IComponent CopyFormsExample() =>
        // show
        Both(form => new El(Tag.Div,
            new CopyText("https://example.com/invite/4f9c2a7e") { Form = form },
            new CopyText("test-key-192.0.2.1-9c3f2e7a41d5") { Form = form }).Class("stack"));
        // end

    [Example("Forms", "Forms of the sortable list", "A list the person puts in order: form A every row a raised card with a hollow where the dragged one lands, form B one set-in surface with numbers where only the held row is coloured. A finger drags by the grip, a mouse by the row.", typeof(SortableList), typeof(PartForm), Wide = true)]
    private static IComponent SortableFormsExample() =>
        // show
        Both(form => new SortableList("order-" + form, "shown-" + form, "move-" + form, "catalog.general.sort.label",
            new SortItem("files", "catalog.sf.files", true, SubKey: "catalog.sf.files_sub"),
            new SortItem("space", "catalog.sf.space", true, SubKey: "catalog.sf.space_sub"),
            new SortItem("backups", "catalog.sf.backups", false, SubKey: "catalog.sf.backups_sub"),
            new SortItem("activity", "catalog.sf.activity", true, SubKey: "catalog.sf.activity_sub")) { Form = form });
        // end

    [Example("Forms", "Forms of the weekday chips", "The days of the week in form A (seven round keys, white is off) and form B (one set-in track, neighbouring days grow together).", typeof(WeekdayChips), typeof(PartForm), Wide = true)]
    private static IComponent WeekdayFormsExample() =>
        // show
        Both(form => new El(Tag.Div,
            new El(Tag.Span, new T("catalog.sf.repeat")).Class("field-label"),
            new WeekdayChips("days-" + form, "catalog.kp.days", [1, 2, 3, 5]) { Form = form, Plain = true }).Class("stack"));
        // end

    [Example("Forms", "Forms of the choice chips", "Choices from data in form A (a key with its symbol, tinted with a ring and a check when ticked) and form B (tiles with a symbol and a box).", typeof(CheckChips), typeof(CheckChip), typeof(PartForm), Wide = true)]
    private static IComponent ChipFormsExample() =>
        // show
        Both(form => new El(Tag.Div,
            new El(Tag.Span, new T("catalog.kp.labels")).Class("field-label"),
            new CheckChips("labels-" + form, "catalog.kp.labels",
                [new("home", "Home", 3) { IconName = "home" }, new("work", "Work", 6) { IconName = "briefcase" }, new("errands", "Errands", 1) { IconName = "cart" }, new("someday", "Someday", 9) { IconName = "clock" }],
                ["work", "errands"]) { Form = form }).Class("stack"));
        // end

    [Example("Icons and marks", "Forms of the gallery", "Pictures in form A (cards, a tap shows one large) and form B (one large picture with arrows and previews, a swipe on a phone). Without script every card and preview is a link to the full picture.", typeof(Gallery), typeof(GalleryItem), typeof(PartForm), Wide = true)]
    private static IComponent GalleryFormsExample() =>
        // show
        Both(form => new Gallery(
            new GalleryItem("/base/catalog/sample/screen-1.svg", "Merkliste") { IconName = Ic.List },
            new GalleryItem("/base/catalog/sample/screen-2.svg", "Einstellungen") { IconName = Ic.Sliders },
            new GalleryItem("/base/catalog/sample/screen-3.svg", "Profil") { IconName = Ic.User }) { Form = form });
        // end
}
