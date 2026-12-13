using Base.Core;
using DockerApp.Updates;

namespace DockerApp.Tests;

/// <summary>The pure rules of the updates (slice 6, decision 74): image references, which tag is newer, the window with a made-up clock, the settings, and when a core update waits for a night.</summary>
public class UpdateRulesTests
{
    [Theory]
    [InlineData("nginx:1.27", "docker.io", "library/nginx", "1.27", "registry-1.docker.io")]
    [InlineData("ghcr.io/example/app:v2.1.0", "ghcr.io", "example/app", "v2.1.0", "ghcr.io")]
    [InlineData("registry.example.com:5000/a/b", "registry.example.com:5000", "a/b", null, "registry.example.com:5000")]
    [InlineData("example/web:3", "docker.io", "example/web", "3", "registry-1.docker.io")]
    public void An_image_reference_is_taken_apart(string text, string registry, string repository, string? tag, string api)
    {
        var r = ImageRef.Parse(text)!;
        Assert.Equal(registry, r.Registry);
        Assert.Equal(repository, r.Repository);
        Assert.Equal(tag, r.Tag);
        Assert.Equal(api, r.ApiHost);
        Assert.Equal(text, r.ToString());
    }

    [Theory]
    [InlineData("${IMAGE}")]
    [InlineData("a b")]
    [InlineData("Nginx:1")]
    [InlineData("web@sha256:abc")]
    [InlineData("")]
    public void A_reference_that_is_no_image_name_is_not_looked_at(string text) => Assert.Null(ImageRef.Parse(text));

    [Fact]
    public void A_new_tag_drops_the_old_fingerprint_and_a_pin_drops_the_tag()
    {
        var digest = "sha256:" + new string('a', 64);
        var r = ImageRef.Parse("ghcr.io/example/app:1.0@" + digest)!;
        Assert.Equal("ghcr.io/example/app:1.1", r.With("1.1", null));
        Assert.Equal("ghcr.io/example/app@" + digest, r.Pinned(digest));
        Assert.Equal("https://github.com/example/app/releases", r.ReleasePage());
        Assert.Null(ImageRef.Parse("nginx:1")!.ReleasePage());
    }

    [Fact]
    public void The_newest_tag_of_the_same_shape_wins_and_another_major_is_marked()
    {
        var tags = new[] { "latest", "1.2.0", "1.2.3", "1.10.0", "1.9.9", "2.0.0", "1.10.0-alpine", "v1.99.0", "1.99" };
        Assert.Equal(new NewerTag("1.10.0", false), UpdateRules.Newest("1.2.0", tags));
        Assert.Equal(new NewerTag("2.0.0", true), UpdateRules.Newest("1.10.0", tags));
        Assert.Null(UpdateRules.Newest("2.0.0", tags));
        Assert.Null(UpdateRules.Newest("latest", tags));
        Assert.Equal(new NewerTag("1.10.0-alpine", false), UpdateRules.Newest("1.2.0-alpine", tags.Append("1.2.0-alpine")));
    }

    [Theory]
    [InlineData("1.2.3", "1.2.4", "patch")]
    [InlineData("1.2.3", "1.3.0", "minor")]
    [InlineData("1.2.3", "2.0.0", "major")]
    [InlineData("latest", "1.0", "change")]
    public void The_kind_of_a_change(string from, string to, string kind) => Assert.Equal(kind, UpdateRules.Change(from, to));

    private static WindowSettings Night(string days = "all", int start = 3, int hours = 2) =>
        UpdateRules.Read(new Dictionary<string, string> { [UpdateRules.WindowOnKey] = "true", [UpdateRules.WindowDaysKey] = "\"" + days + "\"", [UpdateRules.WindowStartKey] = start.ToString(), [UpdateRules.WindowHoursKey] = hours.ToString() });

    [Fact]
    public void The_window_is_open_only_inside_its_hours_and_on_its_days()
    {
        var w = Night("weekdays");
        var monday = new DateTime(2026, 12, 7, 3, 30, 0); // a Monday
        Assert.Equal(new DateOnly(2026, 12, 7), UpdateRules.WindowDay(monday, w));
        Assert.Null(UpdateRules.WindowDay(monday.AddHours(-1), w));
        Assert.Null(UpdateRules.WindowDay(monday.AddHours(1.5), w));
        Assert.Null(UpdateRules.WindowDay(new DateTime(2026, 12, 12, 3, 30, 0), w)); // a Saturday
        Assert.Null(UpdateRules.WindowDay(monday, UpdateRules.Read(new Dictionary<string, string>())));
    }

    [Fact]
    public void A_window_over_midnight_belongs_to_the_day_it_started()
    {
        var w = Night("fri", 23, 3);
        Assert.Equal(new DateOnly(2026, 12, 4), UpdateRules.WindowDay(new DateTime(2026, 12, 5, 1, 0, 0), w));
        Assert.Null(UpdateRules.WindowDay(new DateTime(2026, 12, 6, 1, 0, 0), w));
    }

    [Fact]
    public void The_next_start_is_the_next_chosen_day()
    {
        var w = Night("sat");
        Assert.Equal(new DateTime(2026, 12, 12, 3, 0, 0), UpdateRules.NextStart(new DateTime(2026, 12, 7, 10, 0, 0), w));
        Assert.Null(UpdateRules.NextStart(new DateTime(2026, 12, 7, 10, 0, 0), WindowSettings.Off));
    }

    [Fact]
    public void Settings_are_clamped_and_default_when_missing()
    {
        var w = UpdateRules.Read(new Dictionary<string, string> { [UpdateRules.WindowHoursKey] = "99", [UpdateRules.WindowStartKey] = "x", [UpdateRules.CheckHoursKey] = "0" });
        Assert.False(w.On);
        Assert.Equal(UpdateRules.MaxHours, w.Hours);
        Assert.Equal(UpdateRules.DefaultStart, w.StartHour);
        Assert.Equal(1, w.CheckHours);
    }

    [Fact]
    public void JulOS_unknown_or_silent_or_busy_counts_as_in_use()
    {
        var now = new ManualTime(new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero)).GetUtcNow();
        Assert.True(UpdateRules.JulosInUse(null, now));
        Assert.True(UpdateRules.JulosInUse(new JulosActivity(0, now.AddMinutes(-11)), now));
        Assert.True(UpdateRules.JulosInUse(new JulosActivity(0, now.AddMinutes(11)), now));
        Assert.True(UpdateRules.JulosInUse(new JulosActivity(2, now), now));
        Assert.False(UpdateRules.JulosInUse(new JulosActivity(0, now.AddMinutes(-1)), now));
    }

    private static UpdateCandidate Cand(string stack, string newRef) => new(stack, "family", "web", "x", newRef, "1", "2", "registry", "minor", null, null, null, false, true, false, true);

    [Fact]
    public void A_mark_names_an_image_exactly_and_a_mark_of_the_old_joined_form_names_each_of_its_images()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var mark = new UpdateFailure("demo", "registry.example.com/a:1.2;registry.example.com/b:2", "rolled_back", now.AddDays(-1));
        Assert.True(UpdateRules.Held([mark], Cand("demo", "registry.example.com/b:2"), now));
        Assert.False(UpdateRules.Held([mark], Cand("demo", "registry.example.com/a:1"), now));                         // a part of a name is no match
        Assert.False(UpdateRules.Held([mark], Cand("other", "registry.example.com/b:2"), now));
        Assert.False(UpdateRules.Held([mark], Cand("demo", "registry.example.com/b:2"), now.AddDays(5)));
    }

    [Fact]
    public void A_failure_holds_for_three_days_and_some_codes_are_transient()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        Assert.True(UpdateRules.Held(now.AddDays(-2), now));
        Assert.False(UpdateRules.Held(now.AddDays(-4), now));
        Assert.True(UpdateRules.IsTransient("julos_in_use"));
        Assert.False(UpdateRules.IsTransient("rolled_back"));
    }
}
