using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>1.11.0 Feature 3: Activity Center timeline (read back from the app log) and the sanitized diagnostic export.</summary>
public sealed class ActivityCenterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "luatools-activity", Guid.NewGuid().ToString("N"));
    private readonly string _log;

    public ActivityCenterTests()
    {
        Directory.CreateDirectory(_dir);
        _log = Path.Combine(_dir, "plugin-backend.log");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string T = "[2026-12-09 18:54:46.843] ";

    [Theory]
    [InlineData("manifest backup: batch: 0 new, 0 updated, 100 unchanged, 0 failed, 6 without manifests", ActivityCategory.Backups)]
    [InlineData("save backup: batch of 3: 1 saved, 1 without saves, 1 in use, 0 failed", ActivityCategory.Backups)]
    [InlineData("snapshot before fix for 10: saves Ok, lua captured", ActivityCategory.Backups)]
    [InlineData("install: 10.lua installed", ActivityCategory.Installs)]
    [InlineData("remove: 10.lua removed", ActivityCategory.Removals)]
    [InlineData("cleanup: app=10 scope=GameFilesOnly lua=False manifests=0 errors=0", ActivityCategory.Removals)]
    [InlineData("health-scan: status=Healthy steamUpdated=False", ActivityCategory.Health)]
    [InlineData("WARN manifest backup: 10 failed (install kept): boom", ActivityCategory.Errors)]
    [InlineData("manifest-install appid=10: source 'x' failed (HttpRequestException); trying the next", ActivityCategory.Errors)]
    [InlineData("health-scan: manual scan failed: IOException: denied", ActivityCategory.Errors)]
    [InlineData("Signed download refused: bad signature", ActivityCategory.Errors)]
    // Final audit 1.11.0: a failure after an appid is an outcome, not a counter.
    [InlineData("save backup: 12345 failed: IOException: denied", ActivityCategory.Errors)]
    [InlineData("save backup: 12340 refused: needs 1 MB, 0 B free", ActivityCategory.Errors)]
    [InlineData("save backup: batch of 3: 1 saved, 0 without saves, 0 in use, 2 failed", ActivityCategory.Errors)]
    [InlineData("vault browser: reinstall of 10 refused: lua differs", ActivityCategory.Errors)]
    [InlineData("vault browser: reinstalled 10 from the vault", ActivityCategory.Installs)]
    public void Classify_sorts_real_log_lines_into_categories(string message, ActivityCategory expected) =>
        ActivityLog.Classify(T + message)!.Category.Should().Be(expected);

    [Theory]
    [InlineData("[2026-12-09 18:54:46.843] HTTP GET /loaded-apps")]
    [InlineData("[2026-12-09 18:54:46.843] DownloadQueue: already queued, reusing item x")]
    [InlineData("   at LuaToolsGui.Services.Foo.Bar()")]
    [InlineData("")]
    public void Classify_skips_noise_and_continuation_lines(string line) =>
        ActivityLog.Classify(line).Should().BeNull();

    /// <summary>The dotted time is read only as a whole: no mixed separators, and the date keeps its dashes.</summary>
    [Theory]
    [InlineData("[2026-12-30 22:05.07.000] install: 10.lua installed")]
    [InlineData("[2026-12-30 22.05:07.000] install: 10.lua installed")]
    [InlineData("[2026.12.30 22.05.07.000] install: 10.lua installed")]
    public void Classify_refuses_a_stamp_with_other_separators(string line) =>
        ActivityLog.Classify(line).Should().BeNull();

    [Fact]
    public void Read_takes_dotted_and_colon_stamps_from_the_same_file()
    {
        File.WriteAllText(_log,
            "[2026-12-30 22.05.07.000] install: 1.lua installed\r\n" +
            "[2026-12-30 22:06:08.000] remove: 1.lua removed\r\n");

        ActivityLog.Read(_log).Select(e => e.When).Should().Equal(
            new DateTime(2026, 12, 30, 22, 6, 8), new DateTime(2026, 12, 30, 22, 5, 7));
    }

    [Fact]
    public void Read_merges_the_rotated_file_newest_first_and_caps_the_count()
    {
        File.WriteAllText(_log + ".1", "[2026-12-08 10:00:00.000] install: 1.lua installed\n");
        File.WriteAllText(_log,
            "[2026-12-09 10:00:00.000] remove: 1.lua removed\r\n" +
            "[2026-12-09 11:00:00.000] HTTP GET /x\r\n" +
            "[2026-12-09 12:00:00.000] health-scan: status=Healthy\r\n");

        var all = ActivityLog.Read(_log);
        all.Select(e => e.Category).Should().Equal(ActivityCategory.Health, ActivityCategory.Removals, ActivityCategory.Installs);
        ActivityLog.Read(_log, max: 1).Should().ContainSingle().Which.Category.Should().Be(ActivityCategory.Health);
        ActivityLog.Read(Path.Combine(_dir, "missing.log")).Should().BeEmpty();
    }

    [Fact]
    public void Read_does_not_block_on_a_log_the_app_is_appending_to()
    {
        File.WriteAllText(_log, T + "install: 2.lua installed\n");
        using var writer = new FileStream(_log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        ActivityLog.Read(_log).Should().ContainSingle();
    }

    [Fact]
    public void Sanitizer_redacts_cookie_headers_to_the_end_of_the_line()
    {
        LogSanitizer.Sanitize("Cookie: steamLoginSecure=abc; sessionid=def").Should().Be("Cookie: " + LogSanitizer.Redacted);
        LogSanitizer.Sanitize("set-cookie=xyz\nnext line").Should().Be("set-cookie=" + LogSanitizer.Redacted + "\nnext line");
    }

    [Fact]
    public void Diagnostic_report_contains_no_profile_path_token_key_cookie_or_decryption_key()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string session = HttpServerService.SessionToken;
        string[] secrets =
        [
            profile,
            session,
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJlLXZhbHVl",
            "smm_0123456789abcdef0123456789abcdef",
            "Bearer-secret-value",
            "steamLoginSecure=topsecret",
            "9f8e7d6c5b4a39281706f5e4d3c2b1a0",
        ];
        string[] lines =
        [
            T + $@"save backup: stored {profile}\AppData\Roaming\x.zip",
            T + $"bridge: X-LuaTools-Token: {session}",
            T + $"auth: got {secrets[2]}",
            T + $"hubcap: key {secrets[3]}",
            T + "http: Authorization: Bearer Bearer-secret-value",
            T + "http: Cookie: steamLoginSecure=topsecret; sessionid=1",
            T + "\"DecryptionKey\"\t\t\"9f8e7d6c5b4a39281706f5e4d3c2b1a0\"",
            T + "{\"decryptionkey\":\"9f8e7d6c5b4a39281706f5e4d3c2b1a0\"}",
        ];

        string report = DiagnosticReport.Build("1.11.0", lines, new DateTime(2026, 12, 9, 12, 0, 0));

        report.Should().StartWith("LuaTools Amethyst diagnostic report");
        report.Should().Contain("Version: 1.11.0").And.Contain("save backup: stored %USERPROFILE%");
        foreach (string secret in secrets)
            report.Should().NotContainEquivalentOf(secret);
        report.Should().NotContain("\u2014");
    }

    [Fact]
    public void The_diagnostic_file_name_is_gregorian_under_a_ui_language_with_another_calendar()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("th-TH"); // Buddhist calendar: 2569
        string path;
        try { path = DiagnosticReport.Write(_dir, _log, "1.11.0", new DateTime(2026, 12, 9, 12, 0, 0)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }

        Path.GetFileName(path).Should().Be("luatools-diagnostic-20261209-120000.txt");
    }

    [Fact]
    public async Task View_model_opens_filters_and_exports_a_sanitized_file()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        File.WriteAllText(_log,
            T + "install: 3.lua installed\n" +
            T + $@"save backup: stored {profile}\x.zip" + "\n" +
            T + "WARN manifest backup: 3 failed (install kept): boom\n");
        string exports = Path.Combine(_dir, "diagnostics");
        string? revealed = null;
        var vm = new ActivityCenterViewModel(_log, exports) { RevealExport = p => revealed = p };

        await vm.OpenAsync();
        vm.IsOpen.Should().BeTrue();
        vm.Rows.Should().HaveCount(3);
        vm.CountText.Should().Be(string.Format(Strings.Activity_Count, 3));

        vm.IsErrorsFilter = true;
        vm.Rows.Should().ContainSingle().Which.IsError.Should().BeTrue();
        vm.IsBackupsFilter = true;
        vm.Rows.Should().ContainSingle().Which.CategoryLabel.Should().Be(Strings.Activity_Filter_Backups);
        vm.IsRemovalsFilter = true;
        vm.Rows.Should().BeEmpty();
        vm.IsEmpty.Should().BeTrue();
        vm.IsAllFilter = true;
        vm.Rows.Should().HaveCount(3);

        await vm.ExportCommand.ExecuteAsync(null);
        vm.StatusFailed.Should().BeFalse();
        revealed.Should().NotBeNull().And.StartWith(exports);
        string text = File.ReadAllText(revealed!);
        text.Should().Contain("install: 3.lua installed").And.NotContainEquivalentOf(profile);
        vm.Status.Should().NotContainEquivalentOf(profile, "the status line hides the profile folder too");

        vm.CloseCommand.Execute(null);
        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task Export_failure_is_reported_and_sanitizes_paths()
    {
        File.WriteAllText(_log, T + "install: 4.lua installed\n");
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string blocker = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var vm = new ActivityCenterViewModel(_log, blocker);

        await vm.ExportCommand.ExecuteAsync(null);

        vm.StatusFailed.Should().BeTrue();
        vm.Status.Should().StartWith(Strings.Activity_ExportFailed.Split('{')[0]);
        if (!string.IsNullOrEmpty(profile))
            vm.Status.Should().NotContainEquivalentOf(profile);
    }

    [Fact]
    public async Task Concurrent_LoadAsync_keeps_newest_timeline_and_clears_IsLoading()
    {
        File.WriteAllText(_log, T + "install: 10.lua installed\n");
        var vm = new ActivityCenterViewModel(_log, Path.Combine(_dir, "diagnostics"));

        await Task.WhenAll(vm.LoadAsync(), vm.LoadAsync());

        vm.IsLoading.Should().BeFalse();
        vm.Rows.Should().ContainSingle().Which.Message.Should().Contain("10.lua");
    }
}
