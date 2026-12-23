using System.Diagnostics;
using System.Text;
using Base.Web.Images;
using DockerApp.Install;
using NetVips;

namespace DockerApp.Tests;

/// <summary>An SVG icon becomes a picture (decision 217). These draw for real with the base's libvips: no database, never skipped.</summary>
public class SvgDrawTests
{
    private const string Head = "<svg xmlns=\"http://www.w3.org/2000/svg\" ";

    private static Task<(NewAsset? Asset, string? Refusal)> Icon(string svg) => SourceImages.AcceptAsync(SourceImages.Icon, 0, Encoding.UTF8.GetBytes(svg), null, TestContext.Current.CancellationToken);

    /// <summary>The pixels of a picture as RGBA.</summary>
    private static (int Width, int Height, Func<int, int, double[]> At, Image Image) Read(byte[] webp)
    {
        var file = Path.Combine(Path.GetTempPath(), "svgdraw-" + Guid.NewGuid().ToString("N") + ".webp");
        File.WriteAllBytes(file, webp);
        try
        {
            using var lazy = Image.NewFromFile(file);
            var image = lazy.CopyMemory();
            return (image.Width, image.Height, (x, y) => image.Getpoint(x, y), image);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task The_libvips_of_the_base_draws_an_svg()
    {
        Assert.True(ImageDerivatives.Available);
        var file = Path.Combine(Path.GetTempPath(), "svgdraw-" + Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllText(file, Head + "width=\"64\" height=\"64\"><rect width=\"64\" height=\"64\" fill=\"red\"/></svg>");
        try { Assert.NotEmpty(await ImageDerivatives.WebpAsync(file, 64, options: new ImageOptions([new ImageLoader("svgload", "VipsForeignLoadSvgFile")]), ct: TestContext.Current.CancellationToken)); }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task A_gradient_with_a_shadow_and_a_path_becomes_a_webp_of_256_pixels_with_a_transparent_corner()
    {
        var (asset, why) = await Icon(Head + "viewBox=\"0 0 24 24\"><defs><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#1d4ed8\"/><stop offset=\"1\" stop-color=\"#f59e0b\"/></linearGradient>"
            + "<filter id=\"s\"><feDropShadow dx=\"0\" dy=\"1\" stdDeviation=\"1\" flood-color=\"black\" flood-opacity=\"0.4\"/></filter></defs><path d=\"M6 6h12v12H6z\" fill=\"url(#g)\" filter=\"url(#s)\"/></svg>");
        Assert.Null(why);
        Assert.Equal("image/webp", asset!.ContentType);
        var (width, height, at, image) = Read(asset.Bytes);
        using var _ = image;
        Assert.Equal((256, 256), (width, height));
        Assert.Equal(0, at(1, 1)[3]);                                   // the corner stays transparent
        Assert.Equal(255, at(128, 128)[3]);
        Assert.True(Math.Abs(at(75, 75)[0] - at(180, 180)[0]) > 40, "one colour only");
    }

    [Fact]
    public async Task A_shape_that_is_wider_than_high_gets_256_on_its_longer_side_and_a_size_stands_for_a_missing_viewbox()
    {
        var (asset, why) = await Icon(Head + "width=\"40px\" height=\"20\"><rect width=\"40\" height=\"20\" fill=\"#000\"/></svg>");
        Assert.Null(why);
        var (width, height, at, image) = Read(asset!.Bytes);
        using var _ = image;
        Assert.Equal((256, 128), (width, height));
        Assert.Equal((0.0, true), (at(250, 120)[0], image.Bands == 3 || at(250, 120)[3] == 255));      // drawn over the whole box, not only its 40 by 20 (an opaque picture is saved without alpha)
        Assert.Equal((null, "not_an_image"), await Icon(Head + "><rect width=\"4\" height=\"4\"/></svg>"));
    }

    [Fact]
    public async Task A_file_with_a_script_and_an_outside_reference_draws_without_them()
    {
        var (asset, why) = await Icon(Head + "viewBox=\"0 0 10 10\" onload=\"alert(1)\"><script>alert(1)</script><image href=\"file:///etc/hostname\" width=\"10\" height=\"10\"/><use href=\"https://example.com/a.svg#b\"/>"
            + "<rect x=\"5\" width=\"5\" height=\"10\" fill=\"#00ff00\"/></svg>");
        Assert.Null(why);
        var (_, _, at, image) = Read(asset!.Bytes);
        using var _ = image;
        Assert.Equal(0, at(60, 128)[3]);                                // nothing where the outside picture would be
        Assert.True(at(200, 128)[1] > 200);
    }

    [Theory]
    [InlineData("viewBox=\"0 0 10 10\"", "<defs><filter id=\"f\"><feGaussianBlur stdDeviation=\"1e300\"/></filter></defs><rect width=\"10\" height=\"10\" filter=\"url(#f)\"/>")]
    [InlineData("viewBox=\"0 0 10 10\"", "<defs><filter id=\"f\" x=\"-1000000\" y=\"-1000000\" width=\"2000000\" height=\"2000000\"><feDropShadow stdDeviation=\"999999\" dx=\"1e200\"/></filter></defs><rect width=\"10\" height=\"10\" filter=\"url(#f)\"/>")]
    [InlineData("viewBox=\"0 0 1e300 1e-300\"", "<rect width=\"1e300\" height=\"1\"/>")]
    [InlineData("viewBox=\"0 0 1e999 1e999\"", "<rect width=\"10\" height=\"10\"/>")]
    [InlineData("width=\"1000000000\" height=\"1000000000\"", "<rect width=\"1e9\" height=\"1e9\"/>")]
    public async Task Huge_numbers_end_in_time_with_a_picture_or_a_fixed_word(string size, string inner)
    {
        var watch = Stopwatch.StartNew();
        var (asset, why) = await Icon(Head + size + ">" + inner + "</svg>");
        Assert.True(watch.Elapsed < ImageDerivatives.Timeout + TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        if (asset is null) Assert.Contains(why, new[] { "not_an_image", "too_large" }); else Assert.Equal("image/webp", asset.ContentType);
    }
}
