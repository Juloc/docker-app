using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The one short note of a row of the stacks list (pure): the tag of an image, and which note wins.</summary>
public class StackHintsTests
{
    private static ContainerRow Box(string? image, string health = "healthy", bool running = true) =>
        new("a", "x", "s", null, null, image, running ? "running" : "exited", running, health, 0, false, 0, null, [], null, CatalogHint.None);

    [Theory]
    [InlineData("postgres:18", "18")]
    [InlineData("registry.example.com:5000/a/b", null)]
    [InlineData("registry.example.com:5000/a/b:1.2@sha256:abc", "1.2")]
    [InlineData("registry.example.com/demo/web@sha256:abc", null)]
    [InlineData(null, null)]
    public void The_tag_of_an_image_reference(string? image, string? tag) => Assert.Equal(tag, StackHints.TagOf(image));

    [Theory]
    [InlineData("a/b:latest", "hint.floating")]
    [InlineData("a/b", "hint.floating")]
    [InlineData("a/b:0.2.0-dev.7", "hint.dev")]
    [InlineData("a/b:1.4", null)]
    public void A_container_has_a_note_about_its_version(string image, string? hint) => Assert.Equal(hint, StackHints.OfContainer(Box(image)));

    [Fact]
    public void The_note_of_a_stack_is_the_first_that_applies()
    {
        var plain = new StackView("s", [Box("a/b:1.4")]);
        Assert.Null(StackHints.OfStack(plain, false, true, false));
        Assert.Equal("hint.update", StackHints.OfStack(plain, true, false, false));
        Assert.Equal("hint.not_adopted", StackHints.OfStack(plain, false, false, false));
        Assert.Null(StackHints.OfStack(plain, false, false, true));        // a core stack is not the app's to take over
        Assert.Equal("hint.floating", StackHints.OfStack(new StackView("s", [Box("a/b:latest"), Box("a/c:1")]), false, true, false));
        Assert.Equal("hint.dev", StackHints.OfStack(new StackView("s", [Box("a/b:1-dev.2")]), false, true, false));
        Assert.Equal("hint.no_health", StackHints.OfStack(new StackView("s", [Box("a/b:1", "none")]), false, true, false));
        Assert.Null(StackHints.OfStack(new StackView("s", [Box("a/b:1", "none", running: false)]), false, true, false));    // a stopped one has no check to miss
    }
}
