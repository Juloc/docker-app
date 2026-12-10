using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>Which services the way back makes again (decision 92): pure.</summary>
public class ComposeDiffTests
{
    private static string File(string julos, string db = "postgres:18", string extra = "") =>
        "services:\n  julos:\n    image: " + julos + "\n" + extra + "  shared-db:\n    image: " + db + "\n    environment:\n      - PW=${DB_PASSWORD}\n";

    [Fact]
    public void Only_the_service_whose_image_changed_is_named()
    {
        Assert.Equal(["julos"], ComposeDiff.ChangedServices(File("j:1"), "", File("j:2"), ""));
    }

    [Fact]
    public void A_variable_a_service_uses_changes_that_service_and_one_nobody_uses_changes_none()
    {
        Assert.Equal(["shared-db"], ComposeDiff.ChangedServices(File("j:1"), "DB_PASSWORD=a\n", File("j:1"), "DB_PASSWORD=b\n"));
        Assert.Empty(ComposeDiff.ChangedServices(File("j:1"), "OTHER=a\n", File("j:1"), "OTHER=b\n")!);
    }

    [Fact]
    public void The_same_version_changes_nothing_also_when_only_comments_and_blank_lines_differ()
    {
        Assert.Empty(ComposeDiff.ChangedServices(File("j:1"), "A=1\n", File("j:1"), "A=1\n")!);
        Assert.Empty(ComposeDiff.ChangedServices(File("j:1"), "", File("j:1", extra: "    # note\n\n"), "")!);
    }

    [Fact]
    public void A_service_in_one_version_only_counts_as_changed_but_only_one_of_the_new_file_is_recreated()
    {
        var one = "services:\n  a:\n    image: x:1\n";
        var two = "services:\n  a:\n    image: x:1\n  b:\n    image: y:1\n";
        Assert.Equal(["b"], ComposeDiff.ChangedServices(one, "", two, ""));
        Assert.Equal(["b"], ComposeDiff.ToRecreate(one, "", two, ""));
        Assert.Equal(["b"], ComposeDiff.ChangedServices(two, "", one, ""));
        Assert.Empty(ComposeDiff.ToRecreate(two, "", one, "")!);
    }

    [Fact]
    public void A_file_that_cannot_be_read_gives_null_so_that_everything_is_made_again()
    {
        Assert.Null(ComposeDiff.ChangedServices("services:\n\tweb:\n", "", File("j:1"), ""));
        Assert.Null(ComposeDiff.ChangedServices(File("j:1"), "", File("j:1"), "A=\"open\n"));
        Assert.Null(ComposeDiff.ToRecreate("", "", File("j:1"), ""));
    }
}
