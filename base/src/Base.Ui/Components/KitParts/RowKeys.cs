using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// The actions at the end of a <see cref="ListRow"/>: as many as keys as the ROW has room for, the rest in one "⋯" (decision 1071). The first is the main key and always a key; the others follow in order, each only once the row is wide enough that
/// the name keeps at least about 14rem. The server writes every action both as a key and as a line of the menu; the row's width (a container query, no script) shows exactly one of the two, so nothing is read twice and the first picture is right.
/// When every action stands as a key there is no "⋯"; one action alone is always a key. A dangerous action stays in the "⋯" at every width when there is more than one other action (<see cref="DangerInMenu"/>). On a phone: the main key round
/// (with an icon), the rest in the "⋯", a sheet with the row's name. Give it as the row's one end. Actions are <see cref="MenuItem.Link"/> or <see cref="MenuItem.Post"/> with a text key.
/// </summary>
public sealed class RowKeys : IComponent
{
    // the widths of a row (rem) at which one more key may show (RowFit.css has a rule for each)
    private static readonly int[] Steps = [24, 28, 32, 36, 40, 44, 48, 56, 64, 72, 80];

    // what stands in a row beside the keys: the name's least width, the tile and the row's padding and gaps; the "⋯"
    private const double Name = 14, Frame = 4.5, More = 3, Gap = 0.25;

    private readonly string? _rowName;
    private readonly MenuItem[] _actions;

    /// <summary><paramref name="rowName"/> is the name of the row (words of data): the first line of the sheet on a phone; null when the name is a text of the app (<see cref="NameKey"/>).</summary>
    public RowKeys(string? rowName, MenuItem main, params MenuItem[] more)
    {
        _rowName = rowName;
        _actions = [main, .. more];
        foreach (var a in _actions)
            if (a.Kind is not (MenuKind.Link or MenuKind.Post) || a.TextKey is null || a.Disabled)
                throw new ArgumentException("An action of a row is a link or a post with a text key, one that can be used.", nameof(more));
    }

    /// <summary>The name of the row as a text key, where it is not data.</summary>
    public string? NameKey { get; init; }

    /// <summary>The look of the main key; the default is the outline key. A dangerous action is a quiet red key wherever it stands.</summary>
    public ButtonKind Kind { get; init; } = ButtonKind.Outline;

    /// <summary>A dangerous action stays in the "⋯" at every width. null (the default): when there is more than one other action.</summary>
    public bool? DangerInMenu { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/RowFit.css");
        var at = Widths(h.Texts);
        h.Open(Tag.Span); h.Class("rks"u8);
        Key(ref h, _actions[0], _actions[0].Danger ? ButtonKind.QuietDanger : Kind);
        for (var i = 1; i < _actions.Length; i++)
        {
            if (at[i] is not { } step) continue;
            h.Open(Tag.Span); h.Class("rks-k"u8); h.Class(KeyClass(step));
            Key(ref h, _actions[i], _actions[i].Danger ? ButtonKind.QuietDanger : ButtonKind.Quiet);
            h.Close(Tag.Span);
        }
        if (_actions.Length > 1)
        {
            var rest = _actions[1..];
            var classes = new string?[rest.Length];
            var all = true;
            var last = 0;
            for (var i = 0; i < rest.Length; i++)
            {
                if (at[i + 1] is not { } step) { all = false; continue; }
                classes[i] = LineClass(step);
                last = step;
            }
            WriteMore(ref h, _rowName ?? (NameKey is not null && h.Texts.TryGet(NameKey, out var name) ? Encoding.UTF8.GetString(name) : null), rest, classes, all ? last : null);
        }
        h.Close(Tag.Span);
    }

    // per action the least width of the row (rem) from which it stands as a key; null: it stays in the "⋯" (the main key has none)
    private int?[] Widths(TextSet texts)
    {
        var at = new int?[_actions.Length];
        var dangerStays = DangerInMenu ?? _actions.Count(a => !a.Danger) > 1;
        var keys = Width(texts, _actions[0]);
        var left = _actions.Length - 1;
        for (var i = 1; i < _actions.Length; i++)
        {
            if (_actions[i].Danger && dangerStays) continue;
            keys += Gap + Width(texts, _actions[i]);
            left--;
            if (StepFor(Frame + Name + keys + (left > 0 ? More : 0)) is not { } step) break;      // no row is that wide: it and what follows stay in the menu
            at[i] = step;
        }
        return at;
    }

    // the first step of a row that has the room; null: no row is that wide
    private static int? StepFor(double need) => Array.Find(Steps, s => s >= need) is var step && step > 0 ? step : null;

    private static string KeyClass(int step) => "rks-k" + step.ToString(CultureInfo.InvariantCulture);

    private static string LineClass(int step) => "rks-m" + step.ToString(CultureInfo.InvariantCulture);

    // the "⋯" with its lines; hidden from the step `gone` on (every line of it stands as a key there)
    private static void WriteMore(ref Html h, string? rowName, MenuItem[] lines, string?[] classes, int? gone)
    {
        h.Open(Tag.Span); h.Class("rks-more"u8); h.Class("row-more"u8); if (gone is { } step) h.Class(LineClass(step));
        new Menu("table.row_menu", lines) { RowName = rowName, KeyClasses = "sm", LineClasses = classes }.Write(ref h);
        h.Close(Tag.Span);
    }

    /// <summary>
    /// The further actions of the plates of one shelf, or of the rows of one update list, in columns of one width (decision 1072): the j-th action that may become a key stands in column j of every plate, the column shows from the same
    /// width of the plate on, and a plate with fewer actions holds the place empty, so the keys and the "⋯" of all plates stand under each other. The steps, the keys and the "⋯" are those of <see cref="RowKeys"/>.
    /// </summary>
    internal sealed class Columns
    {
        // the widths of a column (rem): the place of the main key, and one for long words; a longer action stays in the "⋯"
        private static readonly double[] Widest = [10.5, 13];

        private readonly int[] _steps;      // per column the step it shows from
        private readonly double _width;
        private readonly bool _keepsMore;   // some plate still has a line in its "⋯" when every column shows

        private Columns(int[] steps, double width, bool keepsMore) { _steps = steps; _width = width; _keepsMore = keepsMore; }

        /// <summary>Null when no plate has actions: the parts then write what they always wrote.</summary>
        /// <param name="texts">The person's words: the width of a column is estimated from them.</param>
        /// <param name="plates">Per plate its further actions and its <see cref="RowKeys.DangerInMenu"/>.</param>
        /// <param name="taken">What stands in a plate besides the columns and the "⋯" (rem): picture, name, main key.</param>
        internal static Columns? Of(TextSet texts, IEnumerable<(MenuItem[] Actions, bool? DangerInMenu)> plates, double taken)
        {
            var all = plates.Where(p => p.Actions.Length > 0).ToList();
            if (all.Count == 0) return null;
            var keyable = all.Select(p => Keyable(texts, p.Actions, p.DangerInMenu)).ToList();
            var width = Widest[0];
            for (var i = 0; i < all.Count; i++)
                foreach (var at in keyable[i])
                    width = Math.Max(width, Array.Find(Widest, w => w >= Width(texts, all[i].Actions[at])));
            var steps = new List<int>();
            var most = keyable.Max(k => k.Count);
            while (steps.Count < most && StepFor(taken + More + (steps.Count + 1) * (width + 2 * Gap)) is { } step) steps.Add(step);
            var keeps = false;
            for (var i = 0; i < all.Count; i++) keeps |= keyable[i].Count < all[i].Actions.Length || keyable[i].Count > steps.Count;
            return new Columns([.. steps], width, keeps);
        }

        // the places in the list of the actions that may stand as a key, in order
        private static List<int> Keyable(TextSet texts, MenuItem[] actions, bool? dangerInMenu)
        {
            var dangerStays = dangerInMenu ?? actions.Count(a => !a.Danger) > 1;
            var at = new List<int>(actions.Length);
            for (var i = 0; i < actions.Length; i++)
                if (!actions[i].Disabled && !(actions[i].Danger && dangerStays) && Width(texts, actions[i]) <= Widest[^1]) at.Add(i);
            return at;
        }

        /// <summary>Checks the further actions of a plate or an update row when it is made.</summary>
        internal static MenuItem[] Checked(MenuItem[] actions, string what)
        {
            ArgumentNullException.ThrowIfNull(actions, what);
            foreach (var a in actions)
                if (a.Kind is not (MenuKind.Link or MenuKind.Post) || a.TextKey is null)
                    throw new ArgumentException("A further action is a link or a post with a text key.", what);
            return [.. actions];
        }

        /// <summary>The columns and the "⋯" of one plate. <paramref name="own"/> is a plate's own menu in a shelf where others have actions: it stands in the place of the "⋯".</summary>
        internal void Write(ref Html h, string rowName, MenuItem[] actions, bool? dangerInMenu, Menu? own)
        {
            h.Use("c/RowFit.css"); h.Use("c/RowKeys.css");
            var keyable = Keyable(h.Texts, actions, dangerInMenu);
            var wide = _width > Widest[0] ? "rks-col-long" : "rks-col";
            h.Open(Tag.Span); h.Class("rks"u8); h.Class("rks-cols"u8);
            var classes = new string?[actions.Length];
            for (var j = 0; j < _steps.Length; j++)
            {
                h.Open(Tag.Span); h.Class("rks-k"u8); h.Class(KeyClass(_steps[j]));
                h.Open(Tag.Span); h.Class(wide);
                if (j < keyable.Count)
                {
                    var a = actions[keyable[j]];
                    Key(ref h, a, a.Danger ? ButtonKind.QuietDanger : ButtonKind.Quiet);
                    classes[keyable[j]] = LineClass(_steps[j]);
                }
                h.Close(Tag.Span);
                h.Close(Tag.Span);
            }
            h.Open(Tag.Span); h.Class("rks-end"u8); if (!_keepsMore && _steps.Length > 0) h.Class(LineClass(_steps[^1]));
            if (actions.Length > 0)
                WriteMore(ref h, rowName, actions, classes, keyable.Count == actions.Length && keyable.Count <= _steps.Length && keyable.Count > 0 ? _steps[keyable.Count - 1] : null);
            else own?.Write(ref h);
            h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
    }

    // the width of a small key, estimated from the length of its words in the person's language
    private static double Width(TextSet texts, in MenuItem a)
    {
        var chars = texts.TryGet(a.TextKey!, out var words) ? Encoding.UTF8.GetCharCount(words) : a.TextKey!.Length;
        return (a.IconName is null ? 1.75 : 3) + chars * 0.43;
    }

    private static void Key(ref Html h, in MenuItem a, ButtonKind kind)
    {
        var round = a.IconName is not null;
        if (a.Kind == MenuKind.Link)
            new LinkButton(a.Target!, a.TextKey!, kind) { IconName = a.IconName, NewTab = a.NewTab, InDesk = a.InDesk, Dialog = a.Dialog, Mini = true, PhoneRound = round }.Write(ref h);
        else
            new PostButton(a.Target!, a.TextKey!) { Kind = kind, IconName = a.IconName, Fields = a.Fields ?? [], Mini = true, PhoneRound = round, Form = PartForm.A }.Write(ref h);
    }
}
