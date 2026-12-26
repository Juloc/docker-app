using Base.Ui;

namespace Base.Web;

/// <summary>The app's name in the language a page is written in (decision 994).</summary>
internal static class AppNames
{
    /// <summary>For a page or part of a signed-in person that needs the name as a string while it loads: the same language the host picks for the page (the person's, else the browser's).</summary>
    public static string NameOnPage(this BaseAppOptions options, PageContext c) =>
        options.LocalName is null ? options.Name : options.NameFor(c.Request.HttpContext.RequestServices.GetRequiredService<TextCatalog>().For(c.Caller?.Language, c.Request.Headers.AcceptLanguage).Language);
}

/// <summary>A text with the app's name in it, in the language of the page.</summary>
internal sealed class SayName(string key, string param, Func<string, string> name) : IComponent
{
    public void Write(ref Html h) => h.T(key, param, name(h.Texts.Language));
}
