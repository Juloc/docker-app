using Base.Ui;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Machine;

namespace DockerApp;

// STOPGAPS for the base (CODE-07): the parts of a dense admin page that the catalogue does not have yet: the state tag, the row actions, the status strip, the day's load panel and the
// "needs a look" list. Each writes classes of the kit and of Assets/app.css only (no style, no script, COLOR-01); the base chief has been told (docs/V1-BUILD.md). When the base has them, these go and the base's parts take their place.

/// <summary>Numbers and sizes in the person's language: "9,4 GB", "180 MB", "3,1 MB/s", "18 %".</summary>
public static class Fmt
{
    private const double Mb = 1024 * 1024, Gb = 1024 * Mb;

    public static string Number(ref Html h, double value, int decimals)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Number(b, value, decimals, h.Texts.Format)]);
    }

    public static string Percent(ref Html h, double value) => Number(ref h, value, 0) + " %";

    /// <summary>A size: gigabytes from one gigabyte on, else megabytes; one decimal below ten.</summary>
    public static string Bytes(ref Html h, double bytes) =>
        bytes >= Gb || bytes / Mb >= 999.5 ? Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0) + " GB" : Number(ref h, bytes / Mb, bytes < 10 * Mb ? 1 : 0) + " MB";

    /// <summary>A size in gigabytes whatever its size (two numbers of a pair stand in the same unit: "9,4 / 16 GB").</summary>
    public static string InGb(ref Html h, double bytes) => Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0);

    public static string Rate(ref Html h, double bytesPerSecond) => Number(ref h, bytesPerSecond / Mb, bytesPerSecond < 10 * Mb ? 1 : 0) + " MB/s";
}

/// <summary>Text with a number made at write time (the person's language and decimals): a size, a percent.</summary>
public delegate string Make(ref Html h);

public sealed class Written(Make make) : IComponent
{
    public void Write(ref Html h) => h.Text(make(ref h));
}

/// <summary>
/// The state of a stack as a tag: the base's <c>StateTag</c> (KIT-05, decision 397) with the page's words and icon. The base's tag takes a key without a number, so a tag with a count
/// ("restarted 3 times") writes the same markup itself (a badge with its icon) until the base's tag takes words with a number.
/// </summary>
public static class StackTags
{
    public static IComponent Of(StackTag tag)
    {
        var state = tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" };
        return tag.Count > 0 ? new CountedTag(state, tag) : new Base.Ui.StateTag(state) { TextKey = tag.TextKey, Icon = tag.Icon };
    }

    /// <summary>The tag straight into the writer, for a cell of an explorer table: the base's <c>StateTag.Write</c> (one width, a word and an icon), or the counted tag.</summary>
    public static void Write(ref Html h, StackTag tag)
    {
        var state = tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" };
        if (tag.Count > 0) new CountedTag(state, tag).Write(ref h); else Base.Ui.StateTag.Write(ref h, state, tag.TextKey, null, tag.Icon);
    }

    /// <summary>The classes of base's badge in the tone of a state (<c>ok</c>, <c>warn</c>, <c>blocked</c>, else quiet), for a word without a sign: the lists of the stacks and of the updates show a state the same way.</summary>
    public static void Badge(ref Html h, string state)
    {
        h.Class("badge"u8); h.Class(state == "ok" ? "ok"u8 : state == "warn" ? "warn"u8 : state == "blocked" ? "danger"u8 : "tertiary"u8);
    }

    private sealed class CountedTag(string state, StackTag tag) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); Badge(ref h, state);
            Icon.Write(ref h, tag.Icon);
            h.T(tag.TextKey, "n", tag.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Close(Tag.Span);
        }
    }
}

/// <summary>The newer version of an image the catalog knows: an arrow and the version, or "current" when there is none.</summary>
public sealed class UpdateHint(string? latest) : IComponent
{
    public void Write(ref Html h)
    {
        if (latest is null) { h.Open(Tag.Span); h.Class("rm"u8); h.T("table.current"); h.Close(Tag.Span); return; }
        h.Open(Tag.Span); h.Class("dk-up"u8); Icon.Write(ref h, "up"); h.Text(latest); h.Close(Tag.Span);
    }
}

/// <summary>A moment as "2 days ago" (the person's language); a dash for none.</summary>
public sealed class AgoText(DateTimeOffset? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (at is { } when) h.Ago(when); else h.Text("–");
    }
}
