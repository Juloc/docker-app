using System.Text;
using System.Xml.Linq;
using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>The new SVG that is written from a foreign one (decision 217): nothing outside the allowlist can come out.</summary>
public class SvgCleanTests
{
    private const string Ns = "http://www.w3.org/2000/svg";

    private static string Doc(string inner, string root = "") => $"<svg xmlns=\"{Ns}\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" xmlns:e=\"https://example.com/e\" viewBox=\"0 0 24 24\" {root}>{inner}</svg>";

    private static string? Clean(string svg) => SvgClean.Clean(Encoding.UTF8.GetBytes(svg)).Bytes is { } b ? Encoding.UTF8.GetString(b) : null;

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<SCRIPT>alert(1)</SCRIPT>")]
    [InlineData("<e:script>alert(1)</e:script>")]
    [InlineData("<svg:script xmlns:svg=\"http://www.w3.org/2000/svg\">alert(1)</svg:script>")]
    [InlineData("<script xmlns=\"http://www.w3.org/1999/xhtml\">alert(1)</script>")]
    [InlineData("<script><![CDATA[alert(1)]]></script>")]
    [InlineData("<![CDATA[<script>alert(1)</script>]]>")]
    [InlineData("<title><![CDATA[<script>alert(1)</script>]]></title>")]
    [InlineData("<title>&lt;script&gt;alert(1)&lt;/script&gt;</title>")]
    [InlineData("<g><g><a><script>alert(1)</script></a></g></g>")]
    [InlineData("<use href=\"#a\"/>")]
    [InlineData("<use xlink:href=\"https://example.com/x.svg#a\"/>")]
    [InlineData("<image href=\"https://example.com/x.png\"/>")]
    [InlineData("<Image xlink:href=\"data:image/png;base64,AAAA\"/>")]
    [InlineData("<text x=\"1\">alert</text>")]
    [InlineData("<style>rect{fill:url(https://example.com/x)}</style>")]
    [InlineData("<STYLE>@import 'https://example.com/a.css';</STYLE>")]
    [InlineData("<foreignObject><body xmlns=\"http://www.w3.org/1999/xhtml\"><img src=\"x\" onerror=\"alert(1)\"/></body></foreignObject>")]
    [InlineData("<animate attributeName=\"href\" values=\"javascript:alert(1)\"/>")]
    [InlineData("<set attributeName=\"onload\" to=\"alert(1)\"/>")]
    [InlineData("<animateTransform attributeName=\"transform\" type=\"rotate\"/>")]
    [InlineData("<rect onload=\"alert(1)\" width=\"1\"/>")]
    [InlineData("<rect OnLoad=\"alert(1)\" width=\"1\"/>")]
    [InlineData("<rect e:onload=\"alert(1)\" width=\"1\"/>")]
    [InlineData("<rect onclick=\"&#97;lert(1)\" width=\"1\"/>")]
    [InlineData("<g href=\"javascript:alert(1)\"/>")]
    [InlineData("<linearGradient id=\"g\" xlink:href=\"https://example.com/g.svg#a\"/>")]
    [InlineData("<rect fill=\"url(https://example.com/x.svg#a)\"/>")]
    [InlineData("<rect fill=\"URL(https://example.com/x)\"/>")]
    [InlineData("<rect fill=\"url(javascript:alert(1))\"/>")]
    [InlineData("<rect fill=\"url(#elsewhere)\"/>")]
    [InlineData("<rect style=\"fill:url(https://example.com/x)\"/>")]
    [InlineData("<rect style=\"background-image:url(https://example.com/x);behavior:url(x.htc)\"/>")]
    [InlineData("<rect style=\"fill:\\75 rl(https://example.com/x)\"/>")]
    [InlineData("<rect style=\"width:expression(alert(1))\"/>")]
    [InlineData("<rect filter=\"url(https://example.com/f#f)\"/>")]
    [InlineData("<filter id=\"f\"><feImage href=\"https://example.com/x.png\"/></filter>")]
    [InlineData("<rect transform=\"javascript:alert(1)\"/>")]
    [InlineData("<path d=\"M0 0 url(https://example.com)\"/>")]
    [InlineData("<!-- alert(1) https://example.com --><?xml-stylesheet href=\"https://example.com/a.css\"?>")]
    [InlineData("<rect class=\"alert\" data-x=\"alert\" xml:base=\"https://example.com/\"/>")]
    public void Nothing_forbidden_comes_out(string inner)
    {
        var made = Clean(Doc(inner, "onload=\"alert(1)\""))!;
        var doc = XDocument.Parse(made);
        Assert.All(doc.Descendants(), e => Assert.Equal(Ns, e.Name.NamespaceName));
        Assert.All(doc.Descendants(), e => Assert.Contains(e.Name.LocalName, new[] { "svg", "g", "defs", "title", "rect", "circle", "ellipse", "line", "polyline", "polygon", "path", "linearGradient", "radialGradient", "stop", "filter", "feDropShadow", "feGaussianBlur" }));
        Assert.DoesNotContain(doc.DescendantNodes(), n => n is XText or XComment or XProcessingInstruction or XDocumentType);
        foreach (var word in new[] { "alert", "script", "http://www.w3.org/1999", "example.com", "href", "javascript", "onload", "onclick", "style", "data:", "url(", "expression", "@import" })
            Assert.DoesNotContain(word, made.Replace(Ns, "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY a \"alert(1)\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><title>&a;</title></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><title>&x;</title></svg>")]
    [InlineData("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"https://example.com/svg11.dtd\"><svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<!DOCTYPE l [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;\">]><svg>&b;</svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><title>&nbsp;</title></svg>")]
    [InlineData("<html><body><svg/></body></html>")]
    [InlineData("<SVG xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<svg xmlns=\"https://example.com/other\"/>")]
    [InlineData("<svg><rect></svg>")]
    [InlineData("<svg/><svg/>")]
    public void A_file_that_is_no_plain_svg_is_refused(string file) => Assert.Equal("not_an_image", SvgClean.Clean(Encoding.UTF8.GetBytes(file)).Refusal);

    [Fact]
    public async Task A_bomb_of_depth_or_of_size_is_refused()
    {
        string Deep(int n, string tag) => Doc(string.Concat(Enumerable.Repeat($"<{tag}>", n)) + string.Concat(Enumerable.Repeat($"</{tag}>", n)));
        foreach (var tag in new[] { "g", "unknown" })
        {
            Assert.Equal("too_complex", SvgClean.Clean(Encoding.UTF8.GetBytes(Deep(SvgClean.MaxDepth + 1, tag))).Refusal);
            Assert.Equal("too_complex", SvgClean.Clean(Encoding.UTF8.GetBytes(Deep(5000, tag))).Refusal);
        }
        Assert.NotNull(Clean(Deep(SvgClean.MaxDepth - 1, "g")));
        Assert.Equal("too_complex", SvgClean.Clean(Encoding.UTF8.GetBytes(Doc(string.Concat(Enumerable.Repeat("<g/>", SvgClean.MaxElements))))).Refusal);
        Assert.Equal("too_large", SvgClean.Clean(Encoding.UTF8.GetBytes(Doc("<!--" + new string('a', SvgClean.MaxBytes) + "-->"))).Refusal);
        // the same refusals through the picture rules, as an icon; a screenshot is never an SVG
        Assert.Equal("too_complex", (await SourceImages.AcceptAsync(SourceImages.Icon, 0, Encoding.UTF8.GetBytes(Deep(50, "g")), null, TestContext.Current.CancellationToken)).Refusal);
        Assert.Equal("not_an_image", SourceImages.Accept(SourceImages.Shot, 0, Encoding.UTF8.GetBytes(Doc("")), null).Refusal);
    }

    [Fact]
    public void A_normal_icon_keeps_its_shapes()
    {
        const string icon = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"512\" height=\"512\" viewBox=\"0 0 512 512\">\n  <title>Notes</title>\n" +
            "  <defs><linearGradient id=\"bg\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#1d4ed8\"/><stop offset=\"100%\" style=\"stop-color: rgb(30, 64, 175); stop-opacity: .9\"/></linearGradient>" +
            "<filter id=\"s\"><feDropShadow dx=\"0\" dy=\"4\" stdDeviation=\"8\" flood-color=\"black\" flood-opacity=\"0.3\"/></filter></defs>\n" +
            "  <rect width=\"512\" height=\"512\" rx=\"96\" fill=\"url(#bg)\"/>\n  <g filter=\"url('#s')\" transform=\"translate(10, 20) scale(1.5)\"><path d=\"M10 10h100v100H10z\" style=\"fill:#fff;stroke:none\" stroke-width=\"2\" stroke-linecap=\"round\"/>" +
            "<circle cx=\"5\" cy=\"5\" r=\"3\"/><ellipse cx=\"1\" cy=\"1\" rx=\"2\" ry=\"3\"/><line x1=\"0\" y1=\"0\" x2=\"9\" y2=\"9\"/><polyline points=\"0,0 1,1\"/><polygon points=\"0 0 1 0 1 1\"/></g>\n</svg>";
        var made = XDocument.Parse(Clean(icon)!);
        var all = made.Descendants().Select(e => e.Name.LocalName).ToList();
        Assert.Equal(["svg", "title", "defs", "linearGradient", "stop", "stop", "filter", "feDropShadow", "rect", "g", "path", "circle", "ellipse", "line", "polyline", "polygon"], all);
        XElement One(string name) => made.Descendants().First(e => e.Name.LocalName == name);
        Assert.Equal("url(#i-bg)", (string)One("rect").Attribute("fill")!);
        Assert.Equal("i-bg", (string)One("linearGradient").Attribute("id")!);
        Assert.Equal("url(#i-s)", (string)One("g").Attribute("filter")!);
        Assert.Equal("translate(10, 20) scale(1.5)", (string)One("g").Attribute("transform")!);
        Assert.Equal(("M10 10h100v100H10z", "#fff", "none", "2"), ((string)One("path").Attribute("d")!, (string)One("path").Attribute("fill")!, (string)One("path").Attribute("stroke")!, (string)One("path").Attribute("stroke-width")!));
        var stop = made.Descendants().Where(e => e.Name.LocalName == "stop").Last();
        Assert.Equal(("rgb(30, 64, 175)", ".9"), ((string)stop.Attribute("stop-color")!, (string)stop.Attribute("stop-opacity")!));
        Assert.Equal("0 0 512 512", (string)made.Root!.Attribute("viewBox")!);
    }
}
