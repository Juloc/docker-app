using System.Text;
using System.Text.Json;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Notifications;

/// <summary>
/// The words of something told to a person outside a request (a notification of a worker or a finished job): there is no page whose language counts, so it is the language the person set (the setting <c>lang</c>), else the app's first one.
/// Used with <see cref="Notifier"/>: <c>var words = await personTexts.ForAsync(person, ct); PersonTexts.Plain(words, "job.done_title", ("name", name))</c>.
/// </summary>
public sealed class PersonTexts(TextCatalog texts, SettingsStore settings)
{
    /// <summary>The texts in the person's language; "system" and anything unknown read as the default.</summary>
    public async Task<TextSet> ForAsync(Guid person, CancellationToken ct)
    {
        var all = await settings.GetAllAsync(person, ct);
        return texts.For(all.TryGetValue("lang", out var json) ? Language(json) : null);
    }

    /// <summary>The language in a stored setting (JSON text), or null when it is none.</summary>
    internal static string? Language(string json)
    {
        try { using var doc = JsonDocument.Parse(json); return doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The text of a key as plain words (a notification holds no markup), each <c>{name}</c> filled in one pass: a value that holds braces itself stays as it is.</summary>
    public static string Plain(TextSet set, string key, params (string Name, string Value)[] words)
    {
        var text = System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(set.Get(key)));
        if (words.Length == 0) return text;
        var made = new StringBuilder(text.Length + 32);
        for (var i = 0; i < text.Length;)
        {
            var end = text[i] == '{' ? text.IndexOf('}', i) : -1;
            var name = end < 0 ? null : text[(i + 1)..end];
            var at = name is null ? -1 : Array.FindIndex(words, w => w.Name == name);
            if (at < 0) { made.Append(text[i++]); continue; }
            made.Append(words[at].Value);
            i = end + 1;
        }
        return made.ToString();
    }
}
