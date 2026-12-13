using DockerApp.Batches;
using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>What the question before a batch leaves out, pure (decision 100: a batch is not a click, so the core and the app itself stay out of it).</summary>
public class BulkRulesTests
{
    private static ContainerRow Row(string name, string stack) =>
        new("id", name, stack, "svc", null, "x/y:1", "running", true, "none", 0, false, 0, null, [], null, CatalogHint.None);

    private static readonly MachineView View = new(null, null, null, [new StackView("caddy", [Row("caddy-1", "caddy")]), new StackView("mine", [Row("mine-1", "mine")]), new StackView("kept", [Row("kept-1", "kept")])], CatalogState.Ok);
    private static readonly HashSet<string> Shielded = ["kept"];

    [Fact]
    public void A_core_stack_by_its_name_a_protected_one_and_a_container_of_them_are_left_out_of_a_batch()
    {
        foreach (var verb in new[] { "stop", "restart", "start" })
        {
            Assert.Equal("protected", BulkRules.Refusal(View, Shielded, "project", verb, "caddy"));
            Assert.Equal("protected", BulkRules.Refusal(View, Shielded, "project", verb, "kept"));
            Assert.Equal("protected", BulkRules.Refusal(View, Shielded, "container", verb, "caddy-1"));
            Assert.Null(BulkRules.Refusal(View, Shielded, "project", verb, "mine"));
            Assert.Null(BulkRules.Refusal(View, Shielded, "container", verb, "mine-1"));
        }
    }
}
