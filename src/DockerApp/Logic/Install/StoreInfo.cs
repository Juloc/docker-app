using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DockerApp.Install;

/// <summary>A text of an app page: one string, or one per language (<c>de</c>, <c>en</c>). Written to JSON as it was read: a string or <c>{"de","en"}</c>.</summary>
[JsonConverter(typeof(LocalTextJson))]
public sealed record LocalText(string? Plain, string? De = null, string? En = null)
{
    public JsonNode ToNode()
    {
        if (Plain is not null) return JsonValue.Create(Plain)!;
        var o = new JsonObject();
        if (De is not null) o["de"] = De;
        if (En is not null) o["en"] = En;
        return o;
    }
}

public sealed class LocalTextJson : JsonConverter<LocalText>
{
    public override LocalText? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var e = doc.RootElement;
        if (e.ValueKind == JsonValueKind.String) return new LocalText(e.GetString());
        string? Of(string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new LocalText(null, Of("de"), Of("en"));
    }

    public override void Write(Utf8JsonWriter writer, LocalText value, JsonSerializerOptions options) => value.ToNode().WriteTo(writer);
}

/// <summary>A screenshot an app's <c>store/install.json</c> names: a path inside its repository and a caption.</summary>
public sealed record StorePicture(string Src, string? Caption);

/// <summary>What the store shows on an app's page (decision 216). The text is what the catalog keeps; <see cref="Icon"/> and <see cref="Screenshots"/> only say what the build reads at the tag (the bytes are kept in the database, not in the catalog).</summary>
public sealed record StoreInfo(LocalText? Description = null, LocalText? ReleaseNotes = null, IReadOnlyList<LocalText>? Features = null, string? Category = null, string? Homepage = null, string? Icon = null, IReadOnlyList<StorePicture>? Screenshots = null, LocalText? Labels = null)
{
    /// <summary>The optional keys of <c>store/install.json</c> that are not the install block: taken off before the block is checked, pinned and written, so a version already in the catalog keeps its pin.</summary>
    public static readonly string[] Keys = ["category", "homepage", "icon", "screenshots", "description", "releaseNotes", "features", "labels"];

    public const int MaxText = 2000, MaxFeature = 160, MaxFeatures = 12, MaxCategory = 40, MaxCaption = 200, MaxLabel = 60;

    public bool HasText => Description is not null || ReleaseNotes is not null || Features is not null || Category is not null || Homepage is not null || Labels is not null;

    /// <summary>Takes the store keys out of the block and gives them back as their own object (empty when there are none).</summary>
    public static JsonObject Split(JsonObject block)
    {
        var mine = new JsonObject();
        foreach (var key in Keys)
            if (block.TryGetPropertyValue(key, out var value)) { block.Remove(key); mine[key] = value; }
        return mine;
    }

    /// <summary>Reads the store keys strictly and bounded. A wrong field is left out and named in <paramref name="warnings"/>; it never refuses anything else.</summary>
    public static StoreInfo Read(JsonElement e, ICollection<string> warnings)
    {
        if (e.ValueKind != JsonValueKind.Object) return new StoreInfo();
        T? Field<T>(string name, Func<JsonElement, T?> read) where T : class
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            var made = read(v);
            if (made is null) warnings.Add(name + " is left out: not as it must be");
            return made;
        }
        var features = Field<IReadOnlyList<LocalText>>("features", v =>
        {
            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > MaxFeatures) return null;
            var all = v.EnumerateArray().Select(x => Local(x, MaxFeature, false)).ToList();
            return all.All(x => x is not null) ? all.Select(x => x!).ToList() : null;
        });
        var shots = Field<IReadOnlyList<StorePicture>>("screenshots", v =>
        {
            if (v.ValueKind != JsonValueKind.Array) return null;
            var all = new List<StorePicture>();
            foreach (var x in v.EnumerateArray())
            {
                if (x.ValueKind != JsonValueKind.Object || !x.TryGetProperty("src", out var s) || s.ValueKind != JsonValueKind.String || !SourceImages.IsInnerPath(s.GetString())) return null;
                string? caption = null;
                if (x.TryGetProperty("caption", out var c) && (c.ValueKind != JsonValueKind.String || (caption = Clean(c.GetString()!, MaxCaption, false)) is null)) return null;
                all.Add(new StorePicture(s.GetString()!, caption));
            }
            if (all.Count > SourceImages.MaxShots) warnings.Add("screenshots: only the first " + SourceImages.MaxShots + " are kept");
            return all.Count == 0 ? null : all.Take(SourceImages.MaxShots).ToList();
        });
        return new StoreInfo(
            Field("description", v => Local(v, MaxText, true)),
            Field("releaseNotes", v => Local(v, MaxText, true)),
            features,
            Field("category", v => v.ValueKind == JsonValueKind.String ? Clean(v.GetString()!, MaxCategory, false) : null),
            Field("homepage", v => v.ValueKind == JsonValueKind.String && SourceEntryParser.IsHomepage(v.GetString()) ? v.GetString() : null),
            Field("icon", v => v.ValueKind == JsonValueKind.String && SourceImages.IsInnerPath(v.GetString()) ? v.GetString() : null),
            shots,
            // the name in one's own language beside the plain label of the install block: an object with the same length and characters as that label
            Field("labels", v => v.ValueKind == JsonValueKind.Object ? Local(v, MaxLabel, false) : null));
    }

    /// <summary>The text part as the catalog keeps it under <c>store</c>.</summary>
    public JsonObject ToCatalog()
    {
        var o = new JsonObject();
        if (Description is not null) o["description"] = Description.ToNode();
        if (ReleaseNotes is not null) o["releaseNotes"] = ReleaseNotes.ToNode();
        if (Features is not null) o["features"] = new JsonArray([.. Features.Select(f => f.ToNode())]);
        if (Category is not null) o["category"] = Category;
        if (Homepage is not null) o["homepage"] = Homepage;
        if (Labels is not null) o["labels"] = Labels.ToNode();
        return o;
    }

    /// <summary>A trimmed text of at most <paramref name="max"/> characters without control characters (line breaks only when <paramref name="lines"/>); null when it is not such a text.</summary>
    public static string? Clean(string text, int max, bool lines)
    {
        var t = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        return t.Length == 0 || t.Length > max || t.Any(c => char.IsControl(c) && !(lines && c == '\n')) ? null : t;
    }

    private static LocalText? Local(JsonElement v, int max, bool lines)
    {
        if (v.ValueKind == JsonValueKind.String) return Clean(v.GetString()!, max, lines) is { } one ? new LocalText(one) : null;
        if (v.ValueKind != JsonValueKind.Object) return null;
        string? de = null, en = null;
        foreach (var p in v.EnumerateObject())
        {
            if (p.Name is not ("de" or "en") || p.Value.ValueKind != JsonValueKind.String || Clean(p.Value.GetString()!, max, lines) is not { } t) return null;
            if (p.Name == "de") de = t; else en = t;
        }
        return de is null && en is null ? null : new LocalText(null, de, en);
    }
}
