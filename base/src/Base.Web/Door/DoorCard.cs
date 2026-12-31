using System.Text;
using Base.Core;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>What the door shows of the app: its name, its mark and the line under the title, made once at start from the app's options.</summary>
internal sealed class DoorBrand(BaseAppOptions options, AppIconFiles icons)
{
    /// <summary>The app's name in a language (decision 994).</summary>
    public string NameFor(string lang) => options.NameFor(lang);

    /// <summary>The drawing of the app's icon, the parts of its glyph in the icon file of the base (the same as the installed app's icon).</summary>
    public string Markup { get; } = Pwa.Glyph(options.Icon);

    /// <summary>The icon of the app as a component: its picture, or the symbol when it has none.</summary>
    public Glyph Mark => _mark ??= new Glyph(Markup) { Picture = icons.Picture };

    private Glyph? _mark;

    /// <summary>The one line under the title: what the app is, in the language of the page; the name of the app when it says nothing (as the 0.x door did).</summary>
    public Localized Line { get; } = options.Description ?? new Localized(options.NameFor("en"), options.NameFor("de"));
}

/// <summary>The mark of the app (its icon, as the door and the installed app show it) for an <see cref="AuthCard"/> on an app's own public page: <c>AppMark.Of(options)</c> with the <see cref="BaseAppOptions"/> the container holds.</summary>
public static class AppMark
{
    public static Glyph Of(BaseAppOptions options) => new(Pwa.Glyph(options.Icon));
}

/// <summary>A text of the app, in the language of the page.</summary>
internal sealed class LocalizedText(Localized text) : IComponent
{
    public void Write(ref Html h) => h.Text(text.For(h.Texts.Language));
}

/// <summary>The button that ends the session: a small form that posts to <c>/sign-out</c> with the session's token (SEC-04). An app puts it where its menu has "Sign out".</summary>
public sealed class SignOutButton : IComponent
{
    public void Write(ref Html h) => new Form("/sign-out", Button.Tonal("auth.sign_out")).Write(ref h);
}

/// <summary>The grouping of a secret for reading aloud and typing: blocks of four.</summary>
internal static class Groups
{
    public static string OfFour(string secret)
    {
        var sb = new StringBuilder(secret.Length + secret.Length / 4);
        for (var i = 0; i < secret.Length; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append(' ');
            sb.Append(secret[i]);
        }
        return sb.ToString();
    }
}
