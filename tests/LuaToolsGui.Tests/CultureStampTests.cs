using System.Globalization;
using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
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

    [Theory]
    [InlineData("da")]
    [InlineData("fi")]
    [InlineData("id")]
    [InlineData("th")]
    public void A_crash_log_stamp_is_a_gregorian_instant_with_colons(string culture) =>
        Under(culture, () => AppLog.Stamp(new DateTime(2026, 12, 30, 22, 5, 7)).Should().Be("2026-12-30 22:05:07"));

    [Fact]
    public void A_line_already_written_with_dots_in_the_time_is_still_read() =>
        ActivityLog.Classify("[2026-12-30 22.05.07.000] install: 10.lua installed")!
            .When.Should().Be(new DateTime(2026, 12, 30, 22, 5, 7));
    // A date with no offset (the orphan-fix catalog writes "2026-11-20") was read with the UI language's
    // calendar: under "th" the year 2026 became a Buddhist one and was shown back as 2026.
    [Theory]
    [InlineData("th", "2026-11-20", "2569")]
    [InlineData("th", "2026-11-20T12:00:00Z", "2569")]
    [InlineData("da", "2026-11-20", "2026")]
    [InlineData("fi", "2026-11-20", "2026")]
    [InlineData("id", "2026-11-20", "2026")]
    public void A_fix_date_is_shown_in_the_ui_calendar(string culture, string createdAt, string year) =>
        Under(culture, () => new FixItemVm(new DenuvoFix { CreatedAt = createdAt })
            .DateLabel.Should().EndWith(year));

    [Theory]
    [InlineData("App.xaml.cs")]
    [InlineData("Program.cs")]
    public void The_crash_and_uninstall_logs_format_no_date_under_the_ui_culture(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src", "LuaToolsGui", file)).Should().NotContain("{DateTime.Now:");

    [Theory]
    [InlineData("2026-11-20")]
    [InlineData("2026-11-20T00:00:00Z")]
    [InlineData("2026-11-19T21:00:00-03:00")]
    public void A_catalog_date_is_read_as_utc_so_it_never_moves_a_day(string iso)
    {
        var parsed = FixItemVm.ParseCatalogDate(iso)!.Value;

        parsed.Offset.Should().Be(TimeSpan.Zero);
        parsed.UtcDateTime.Should().Be(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln not found above the test output.");
    }
}
