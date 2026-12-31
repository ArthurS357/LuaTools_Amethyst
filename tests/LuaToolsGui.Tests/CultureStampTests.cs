using System.Globalization;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Dates that leave the screen (log line, API filter) must not follow the UI language: "th" writes the year
/// 2569, and "da", "fi" and "id" turn the ':' of a custom format into '.'.
/// </summary>
public sealed class CultureStampTests
{
    private static void Under(string culture, Action act)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { act(); }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData("da")]
    [InlineData("fi")]
    [InlineData("id")]
    [InlineData("th")]
    public void A_logged_line_is_read_back_by_the_activity_center(string culture)
    {
        string marker = $"install: culture probe {culture} {Environment.TickCount64}";
        var before = DateTime.Now.AddSeconds(-1);

        Under(culture, () => AppLog.Log(marker));

        string line = TestLogRedirect.ReadLog().Split('\n').Last(l => l.Contains(marker)).TrimEnd('\r');
        var entry = ActivityLog.Classify(line);
        entry.Should().NotBeNull(line);
        entry!.When.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now.AddSeconds(1));
    }

    [Theory]
    [InlineData("da")]
    [InlineData("fi")]
    [InlineData("id")]
    [InlineData("th")]
    public void The_daily_usage_filter_is_a_gregorian_iso_instant(string culture) =>
        Under(culture, () => LuaToolsApiClient
            .DailyUsageSince(new DateTime(2026, 12, 30, 22, 5, 7, DateTimeKind.Utc))
            .Should().Be("2026-12-30T00:00:00Z"));

    [Theory]
    [InlineData("da")]
    [InlineData("fi")]
    [InlineData("id")]
    [InlineData("th")]
    public void The_diagnostic_header_is_a_gregorian_instant_with_colons(string culture) =>
        Under(culture, () => DiagnosticReport
            .Build("1.11.3", [], new DateTime(2026, 12, 30, 22, 5, 7))
            .Should().Contain("Generated: 2026-12-30 22:05:07"));

    [Fact]
    public void A_line_already_written_with_dots_in_the_time_is_still_read() =>
        ActivityLog.Classify("[2026-12-30 22.05.07.000] install: 10.lua installed")!
            .When.Should().Be(new DateTime(2026, 12, 30, 22, 5, 7));
}
