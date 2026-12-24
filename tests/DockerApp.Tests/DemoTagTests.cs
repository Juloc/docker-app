using DockerApp.Updates;

namespace DockerApp.Tests;

/// <summary>The tag of the demonstration image (decision 244) is no version: nothing offers it, and nothing offers anything to it.</summary>
public class DemoTagTests
{
    [Theory]
    [InlineData("demo-1a2b3c4")]
    [InlineData("demo-1234567")]
    public void A_demo_tag_is_no_version_for_the_update_check_or_the_catalog(string tag)
    {
        Assert.Null(UpdateRules.ParseTag(tag));
        Assert.Null(UpdateRules.Newest("0.2.1", [tag]));
        Assert.Null(UpdateRules.Newest("0.2.1-dev.53", [tag]));
        Assert.Null(UpdateRules.Newest(tag, ["0.3.0", "demo-9999999"]));
        Assert.False(CatalogFile.IsVersion(tag));
    }
}
