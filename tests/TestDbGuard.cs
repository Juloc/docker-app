// Made from the base (templates/app/tests/TestDbGuard.cs, base 1.2.0): the guard of the database tests (TEST-01).
// The test project links this file (its csproj) and asks for its database through it, as AppKit does:
//     var admin = TestDbGuard.Require("BASE_TEST_DB");
// On a developer's machine a missing database skips the database tests (base/tools/check.sh starts one); in CI (CI=true, which every CI sets)
// it fails them, so a workflow without its database can never pass by skipping what protects.
namespace DockerApp.Tests;

internal static class TestDbGuard
{
    /// <summary>The connection string in <paramref name="variable"/>; skips the test without one, or fails it in CI.</summary>
    public static string Require(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(value) && InCi(Environment.GetEnvironmentVariable("CI")))
            Assert.Fail($"{variable} is not set, and in CI a database test never skips (TEST-01).");
        Assert.SkipWhen(string.IsNullOrEmpty(value), $"{variable} is not set (use scripts/test.sh)");
        return value!;
    }

    public static bool InCi(string? ci) => string.Equals(ci, "true", StringComparison.OrdinalIgnoreCase) || ci == "1";
}
