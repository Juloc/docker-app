using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The bodies of the first page, the list of the stacks and the page of one stack, each ONE component made from the same data twice: by the page at load and by the part that its live region asks for again (DECISIONS 36). The look is the
/// agreed one: dense on a wide screen, the kit's two-line rows on a phone (docs/V1-BUILD.md). Words from the texts, values encoded, classes of the kit and of <c>Assets/app.css</c> only.
/// </summary>
public static class OverviewBodies
{
    // ------------------------------------------------------------------ shared

    /// <summary>The notices of a failed look at Docker or at the catalog.</summary>
    public static IEnumerable<IComponent> Problems(string? error, bool haveStacks, CatalogState catalog)
    {
        if (error is { } e && e != "not_read" || error == "not_read" && !haveStacks)
            yield return new Notice(haveStacks ? "warn" : "danger", new T(Display.ErrorKey(error!)), new Text(" "), new T(haveStacks ? "engine.err.stale" : "engine.err.none_yet"));
        if (catalog == CatalogState.Refused) yield return new Notice("warn", new T("machine.catalog_refused"));
    }

    private static string KindKey(string kind) => kind switch { "family" => "kind.family", "core" => "kind.core", _ => "kind.foreign" };

    /// <summary>How many stacks run that the app does not keep yet (the family's loose containers are no stack).</summary>
    public static int NotAdopted(IReadOnlyList<StackLine> stacks) => stacks.Count(s => !s.Adopted && s.Name != StackMath.Apps);
}
