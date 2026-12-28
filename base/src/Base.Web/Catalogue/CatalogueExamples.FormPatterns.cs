using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The page patterns for editing: the form dialog (small and large) and the form page. Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Dialogs", "Form dialog", "One form in a dialog; FormPage<T> is the same on a page. Everything a dialog can hold stands at /base/catalog/dialog.", typeof(FormDialog<>), typeof(FormPage<>), typeof(FormSize))]
    private static IComponent FormDialogExample()
    {
        // show
        return new FormDialog<int>("catalog.dialog.title", Here, "/base/catalog", 0,
            _ => [new FormControl("title", "catalog.field.title", FormState.Empty)]);
        // end
    }
}
