using Base.Core;
using DockerApp.Registry;
using DockerApp.Updates;
using Microsoft.Extensions.Logging.Abstractions;

namespace DockerApp.Tests;

/// <summary>The registry client against a fake registry on a local port (no network): the anonymous token flow, the tag list with a second page, a moved tag's fingerprint, the fixed codes, the bound on an answer.</summary>
public class RegistryClientTests
{
    private static ImageRef Image(string text = "registry.example.com/demo/web:1.0") => ImageRef.Parse(text)!;
    private static RegistryClient Client(FakeRegistry r) => new(r.Routes, TimeProvider.System, NullLogger<RegistryClient>.Instance);

    [Fact]
    public async Task Tags_come_through_the_token_flow_and_the_token_is_kept()
    {
        await using var reg = new FakeRegistry();
        reg.Tags["demo/web"] = ["1.0", "1.1", "2.0"];
        using var client = Client(reg);
        var first = await client.TagsAsync(Image(), default);
        Assert.True(first.Ok);
        Assert.Equal(["1.0", "1.1", "2.0"], first.Value!);
        await client.TagsAsync(Image(), default);
        Assert.Equal(1, reg.TokenCalls);
    }

    [Fact]
    public async Task A_second_page_is_followed()
    {
        await using var reg = new FakeRegistry { Paged = true };
        reg.Tags["demo/web"] = ["1.0", "1.1"];
        using var client = Client(reg);
        Assert.Equal(["1.0", "1.1"], (await client.TagsAsync(Image(), default)).Value!);
    }

    [Fact]
    public async Task The_fingerprint_of_a_tag_is_read_from_the_manifest_header()
    {
        await using var reg = new FakeRegistry();
        var digest = "sha256:" + new string('b', 64);
        reg.Digests["demo/web:latest"] = digest;
        using var client = Client(reg);
        Assert.Equal(digest, (await client.DigestAsync(Image("registry.example.com/demo/web:latest"), "latest", default)).Value);
        Assert.Equal("registry_not_found", (await client.DigestAsync(Image(), "nope", default)).Error!.Code);
    }

    [Theory]
    [InlineData(404, "registry_not_found")]
    [InlineData(403, "registry_denied")]
    [InlineData(429, "registry_rate_limited")]
    [InlineData(503, "registry_unreachable")]
    public async Task A_failure_is_one_fixed_code(int status, string code)
    {
        await using var reg = new FakeRegistry { Status = status };
        reg.Tags["demo/web"] = ["1.0"];
        using var client = Client(reg);
        Assert.Equal(code, (await client.TagsAsync(Image(), default)).Error!.Code);
    }

    [Fact]
    public async Task An_answer_over_the_bound_is_refused()
    {
        await using var reg = new FakeRegistry { PadTags = true };
        reg.Tags["demo/web"] = ["1.0"];
        using var client = Client(reg);
        Assert.Equal("registry_bad_answer", (await client.TagsAsync(Image(), default)).Error!.Code);
    }

    [Fact]
    public async Task A_token_server_that_is_not_accepted_gives_no_token_and_no_call_goes_on()
    {
        await using var reg = new FakeRegistry();
        reg.Tags["demo/web"] = ["1.0"];
        using var client = new RegistryClient(new RegistryRoutes(_ => "http://" + reg.Host, (_, _) => false), TimeProvider.System, NullLogger<RegistryClient>.Instance);
        Assert.Equal("registry_denied", (await client.TagsAsync(Image(), default)).Error!.Code);
        Assert.Equal(0, reg.TokenCalls);
    }

    [Fact]
    public void The_default_routes_accept_only_the_registrys_own_https_token_server()
    {
        var ok = RegistryRoutes.Default.RealmOk;
        Assert.True(ok("registry-1.docker.io", new Uri("https://auth.docker.io/token")));
        Assert.False(ok("registry-1.docker.io", new Uri("https://evil.example.net/token")));
        Assert.False(ok("ghcr.io", new Uri("http://ghcr.io/token")));
        Assert.True(ok("ghcr.io", new Uri("https://ghcr.io/token")));
    }
}
