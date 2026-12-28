using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the choice lists: <see cref="PickField"/> (one of many, with its window) and <see cref="CheckTree"/> (several). The rows are made up.</summary>
internal static partial class CatalogueExamples
{
    [Example("Choose and tidy", "Pick field", "One of a few: a field that shows the chosen row and opens a window with the list. A second line says the bank or an amount. Under eight rows there is no search. Without script the choices stand under the label as radio buttons.", typeof(PickField))]
    private static IComponent PickFieldExample()
    {
        // show
        PickRow[] accounts =
        [
            new("daily", "Everyday account") { Sub = "Example Bank", Icon = "bank", Colour = 1 },
            new("bills", "Bills") { Sub = "Example Bank", Icon = "bank", Colour = 1 },
            new("buffer", "Rainy day") { Sub = "Sample Savings", Icon = "shield", Colour = 3 },
            new("trip", "Travel pot") { Sub = "Sample Savings", Icon = "bus", Colour = 4 },
            new("shared", "Household, shared") { Sub = "Demo Credit Union", Icon = "house-loan", Colour = 5 },
            new("cash", "Cash") { Sub = "1 240.00", Icon = "cart", Colour = 7 },
        ];
        return new PickField("account", "catalog.pick.account", FormState.Empty, accounts) { Start = "daily", Recent = ["daily", "cash"] };
        // end
    }

    [Example("Choose and tidy", "Pick field, a tree", "One of many from a tree of any depth: search on top, what was used last, groups that fold with the browser's own details, a pencil at every row, \"New in …\" as the last row of a group and a plus at a row that holds nothing. With more than eleven top rows the window takes its full height from the start. A key lays the app's own dialog page over the window (Source says where the rows are read anew).", typeof(PickList), typeof(PickRow))]
    private static IComponent PickTreeExample()
    {
        // show
        return new PickField("category", "catalog.pick.category", FormState.Empty, CategoryRows())
        {
            NoneKey = "picker.none", Recent = ["bread", "power", "train"], NewHref = "/base/catalog?pick=new", NewKey = "picker.new", Source = "/base/catalog?pick=rows",
        };
        // end
    }

    [Example("Choose and tidy", "Check tree", "Several of a tree: the box of a row that holds others ticks all of them and shows a dash while only some are ticked. Folding is the browser's own details; from eight rows there is a search.", typeof(CheckTree))]
    private static IComponent CheckTreeExample()
    {
        // show
        PickRow[] rows =
        [
            new("north", "Example Bank") { Choosable = false, Icon = "bank", Colour = 1 },
            new("n1", "Everyday account", "north") { Icon = "cart", Colour = 1, End = "2 410.00" },
            new("n2", "Bills", "north") { Icon = "bolt", Colour = 1, End = "380.00" },
            new("south", "Sample Savings") { Choosable = false, Icon = "bank", Colour = 3 },
            new("s1", "Rainy day", "south") { Icon = "shield", Colour = 3, End = "5 000.00" },
            new("s2", "Travel pot", "south") { Icon = "bus", Colour = 3, End = "640.00" },
            new("cash", "Cash") { Icon = "cart", Colour = 7, Sub = "Wallet" },
        ];
        return new CheckTree("accounts", "catalog.pick.accounts", rows) { Selected = ["n1", "s1", "s2"] };
        // end
    }

    /// <summary>The made-up tree of the examples: forty rows on three levels. An edit and an add address at every row, none under the lowest level.</summary>
    internal static List<PickRow> CategoryRows()
    {
        var rows = new List<PickRow>(41);
        void Top(string id, string name, string icon, int colour, params (string Id, string Name, string[] Under)[] kids)
        {
            rows.Add(Row(id, name, null, icon, colour, 1));
            foreach (var k in kids)
            {
                rows.Add(Row(k.Id, k.Name, id, icon, colour, 2));
                foreach (var u in k.Under) rows.Add(Row(u.ToLowerInvariant().Replace(' ', '-'), u, k.Id, icon, colour, 3));
            }
        }
        static PickRow Row(string id, string name, string? parent, string icon, int colour, int depth) => new(id, name, parent)
        {
            Icon = icon, Colour = colour, EditHref = "/base/catalog?pick=new&row=" + id, AddHref = depth < 3 ? "/base/catalog?pick=new&under=" + id : null,
        };
        Top("food", "Food", "cart", 2, ("groceries", "Groceries", ["Bread", "Vegetables", "Drinks"]), ("out", "Eating out", ["Lunch", "Coffee"]));
        Top("home", "Home", "house-loan", 0, ("rent", "Rent", []), ("energy", "Energy", ["Power", "Heating"]), ("furniture", "Furniture and household goods of every kind", []));
        Top("travel", "Travel", "bus", 4, ("transit", "Public transport", ["Train", "Tram"]), ("car", "Car", ["Fuel", "Repairs"]));
        Top("fun", "Leisure", "ticket", 6, ("sport", "Sport", []), ("culture", "Culture", ["Cinema"]));
        Top("health", "Health", "shield", 3, ("pharmacy", "Pharmacy", []), ("doctor", "Doctor", []));
        Top("clothes", "Clothing", "cart", 5);
        Top("learning", "Learning", "file", 1, ("books", "Books", []), ("courses", "Courses", []));
        Top("gifts", "Gifts", "ticket", 8, ("birthdays", "Birthdays", []));
        Top("pets", "Pets", "shield", 9, ("vet", "Vet", []), ("feed", "Pet food", []));
        Top("insurance", "Insurance", "shield", 1);
        Top("fees", "Fees", "file", 7);
        Top("other", "Everything else", "file", 9);
        return rows;
    }
}
