using System.IO;
using System.Reflection;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The AmethystTool card's <c>[shadow] record</c> / <c>auto_migrate</c> switches (engine v1.6.0). They edit the
/// same <c>amethysttool.toml</c> as Denuvo Mode through the same line-level writer, so what is pinned here is
/// the part that is new: the engine defaults when a key is absent, that each write touches one line only,
/// that two switches written back to back cannot undo each other, and the inline "record is off" hint.
/// </summary>
public class AmethystToolShadowSwitchesTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AmethystToolShadowSwitchesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
        GC.SuppressFinalize(this);
    }

    private const string Typical =
        "# AmethystTool config\r\n" +
        "[compatibility]\r\n" +
        "denuvo_aliases = true # TokeerDRM\r\n" +
        "\r\n" +
        "[log]\r\n" +
        "level = \"info\"\r\n";

    private string Config(string content)
    {
        string path = Path.Combine(_dir, AmethystToolConfig.FileName);
        File.WriteAllText(path, content);
        return path;
    }

    // ── Reading: engine defaults are record = false, auto_migrate = true ──

    [Theory]
    [InlineData("", false, true)]
    [InlineData(Typical, false, true)]                                     // no [shadow] at all
    [InlineData("[shadow]\nrecord = true\n", true, true)]                  // partial: auto_migrate absent
    [InlineData("[shadow]\nauto_migrate = false\n", false, false)]         // partial: record absent
    [InlineData("[shadow]\nrecord = true\nauto_migrate = false\n", true, false)]
    [InlineData("[shadow]\nrecord = \"yes\"\nauto_migrate = 1\n", false, true)] // not booleans
    [InlineData("[other]\nrecord = true\nauto_migrate = false\n", false, true)] // another table's keys
    public void Absent_or_invalid_keys_read_as_the_engine_defaults(string toml, bool record, bool autoMigrate)
    {
        AmethystToolConfig.ReadShadowRecord(toml).Should().Be(record);
        AmethystToolConfig.ReadShadowAutoMigrate(toml).Should().Be(autoMigrate);
    }

    [Fact]
    public void The_file_on_disk_is_read_and_a_missing_one_reads_as_unavailable()
    {
        string path = Path.Combine(_dir, AmethystToolConfig.FileName);
        AmethystToolService.ReadShadowSettings(path).Should().BeNull("no file disables both switches");

        Config(Typical + "\r\n[shadow]\r\nrecord = true\r\n");
        AmethystToolService.ReadShadowSettings(path).Should().Be((true, true));
    }

    // ── Writing ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Turning_record_on_adds_the_section_and_leaves_every_other_line_byte_for_byte()
    {
        string path = Config(Typical);

        var (ok, error) = await AmethystToolService.SetBoolAsync(
            path, AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowRecordKey, true, default);

        ok.Should().BeTrue(error);
        (await File.ReadAllTextAsync(path)).Should().Be(Typical + "\r\n[shadow]\r\nrecord = true\r\n");
        AmethystToolService.ReadDenuvoAliases(path).Should().BeTrue("denuvo_aliases is untouched");
    }

    [Fact]
    public async Task Turning_auto_migrate_off_edits_only_its_own_line()
    {
        string original = Typical + "\r\n[shadow]\r\nrecord = true\r\nauto_migrate = true # v1.6.0\r\n";
        string path = Config(original);

        var (ok, _) = await AmethystToolService.SetBoolAsync(
            path, AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowAutoMigrateKey, false, default);

        ok.Should().BeTrue();
        (await File.ReadAllTextAsync(path)).Should().Be(original.Replace("auto_migrate = true", "auto_migrate = false"));
    }

    [Fact]
    public async Task Two_switches_written_at_once_both_land()
    {
        // Each write is read-modify-write of the same file; without serialising them the second write is
        // computed from the text the first had not yet replaced, and silently undoes it.
        string path = Config(Typical);

        var results = await Task.WhenAll(
            AmethystToolService.SetBoolAsync(path, AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowRecordKey, true, default),
            AmethystToolService.SetBoolAsync(path, AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowAutoMigrateKey, false, default),
            AmethystToolService.SetDenuvoAliasesAsync(path, enabled: false));

        results.Should().OnlyContain(r => r.ok);
        AmethystToolService.ReadShadowSettings(path).Should().Be((true, false));
        AmethystToolService.ReadDenuvoAliases(path).Should().BeFalse();
    }

    [Fact]
    public async Task A_missing_config_is_reported_and_never_created()
    {
        string path = Path.Combine(_dir, AmethystToolConfig.FileName);

        var (ok, error) = await AmethystToolService.SetBoolAsync(
            path, AmethystToolConfig.ShadowSection, AmethystToolConfig.ShadowRecordKey, true, default);

        ok.Should().BeFalse();
        error.Should().Be(string.Format(Strings.Amethyst_Denuvo_NoConfig, AmethystToolConfig.FileName));
        File.Exists(path).Should().BeFalse();
    }

    // ── The card ─────────────────────────────────────────────────────────

    private sealed class FakeService : AmethystToolService
    {
        public FakeService() : base(null!, null!, null!, null!, null!, null!) { }

        public bool Installed { get; init; } = true;
        public bool ConfigExists { get; init; } = true;
        public bool Record { get; set; }
        public bool AutoMigrate { get; set; } = true;
        public bool WritesFail { get; init; }
        public List<(string Key, bool Value)> Writes { get; } = [];

        public override bool IsInstalledLocally() => Installed;
        public override bool IsActive => Installed;
        public override bool CanUninstall => true;
        public override string? LastBackupDirectory => null;
        public override Task<AmethystToolStatus> GetStatusAsync(bool force = false, CancellationToken ct = default) =>
            Task.FromResult(new AmethystToolStatus(Installed, "v1.6.0", "v1.6.0", false, false));
        public override bool? ReadDenuvoAliases() => ConfigExists ? false : null;
        public override (bool Record, bool AutoMigrate)? ReadShadowSettings() =>
            ConfigExists ? (Record, AutoMigrate) : null;

        public override Task<(bool ok, string? error)> SetShadowRecordAsync(bool enabled, CancellationToken ct = default) =>
            Write("record", enabled, v => Record = v);

        public override Task<(bool ok, string? error)> SetShadowAutoMigrateAsync(bool enabled, CancellationToken ct = default) =>
            Write("auto_migrate", enabled, v => AutoMigrate = v);

        private Task<(bool ok, string? error)> Write(string key, bool value, Action<bool> apply)
        {
            Writes.Add((key, value));
            if (WritesFail) return Task.FromResult<(bool, string?)>((false, "access denied"));
            apply(value);
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private sealed class RecordingToast : ToastService
    {
        public List<(string Title, string Message, bool Error)> Shown { get; } = [];

        public override void Show(string title, string message, bool error = false, TimeSpan? duration = null) =>
            Shown.Add((title, message, error));
    }

    [Fact]
    public async Task The_card_reads_both_switches_from_the_file()
    {
        var vm = new AmethystToolViewModel(new FakeService { Record = true, AutoMigrate = false }, new ToastService());

        await vm.LoadAsync();

        vm.ShadowRecordEnabled.Should().BeTrue();
        vm.ShadowAutoMigrateEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task No_config_file_shows_the_engine_defaults_and_disables_the_switches()
    {
        var card = new AmethystToolViewModel(new FakeService { ConfigExists = false }, new ToastService());
        var page = new ModeViewModel(null!, new ToastService(), null!, null!, card);

        await card.LoadAsync();

        card.ShadowRecordEnabled.Should().BeFalse();
        card.ShadowAutoMigrateEnabled.Should().BeTrue();
        page.CanEditAmethystConfig.Should().BeFalse();
    }

    [Fact]
    public async Task Clicking_record_writes_it_and_reports_success()
    {
        var svc = new FakeService();
        var toast = new RecordingToast();
        var vm = new AmethystToolViewModel(svc, toast);
        await vm.LoadAsync();

        await vm.ToggleShadowRecordCommand.ExecuteAsync(null);

        svc.Writes.Should().Equal(("record", true));
        vm.ShadowRecordEnabled.Should().BeTrue();
        toast.Shown.Should().ContainSingle()
            .Which.Should().Be((Strings.Amethyst_ShadowRecord_Label, Strings.Amethyst_Setting_Toast_On, false));
    }

    [Fact]
    public async Task Clicking_auto_migrate_writes_the_opposite_value()
    {
        var svc = new FakeService();
        var vm = new AmethystToolViewModel(svc, new ToastService());
        await vm.LoadAsync();

        await vm.ToggleShadowAutoMigrateCommand.ExecuteAsync(null);

        svc.Writes.Should().Equal(("auto_migrate", false));
        vm.ShadowAutoMigrateEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_write_snaps_the_switch_back_shows_an_error_and_writes_once()
    {
        var svc = new FakeService { WritesFail = true };
        var toast = new RecordingToast();
        var vm = new AmethystToolViewModel(svc, toast);
        await vm.LoadAsync();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.ToggleShadowRecordCommand.ExecuteAsync(null);

        vm.ShadowRecordEnabled.Should().BeFalse();
        raised.Should().Contain(nameof(AmethystToolViewModel.ShadowRecordEnabled),
            "the switch already flipped itself; only a change notification puts it back");
        svc.Writes.Should().ContainSingle("a failed write is reported, not retried");
        toast.Shown.Should().ContainSingle().Which.Should().Be((Strings.Amethyst_ShadowRecord_Label,
            string.Format(Strings.Amethyst_Setting_Toast_Failed, "access denied"), true));
    }

    [Fact]
    public async Task Without_a_config_file_a_click_writes_nothing()
    {
        var svc = new FakeService { ConfigExists = false };
        var vm = new AmethystToolViewModel(svc, new ToastService());
        await vm.LoadAsync();

        await vm.ToggleShadowRecordCommand.ExecuteAsync(null);
        await vm.ToggleShadowAutoMigrateCommand.ExecuteAsync(null);

        svc.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true, true, false, true)]   // the one case: auto-migration with nothing recorded
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(false, true, true, false, false)] // engine not installed
    [InlineData(true, false, true, false, false)] // no amethysttool.toml
    public async Task The_record_hint_shows_only_for_auto_migrate_without_record_on_an_installed_engine(
        bool installed, bool configExists, bool autoMigrate, bool record, bool expected)
    {
        var vm = new AmethystToolViewModel(new FakeService
        {
            Installed = installed,
            ConfigExists = configExists,
            AutoMigrate = autoMigrate,
            Record = record,
        }, new ToastService());

        await vm.LoadAsync();

        vm.ShowShadowRecordHint.Should().Be(expected);
    }

    [Fact]
    public async Task Turning_record_on_hides_the_hint_without_touching_auto_migrate()
    {
        var svc = new FakeService();
        var vm = new AmethystToolViewModel(svc, new ToastService());
        await vm.LoadAsync();
        vm.ShowShadowRecordHint.Should().BeTrue();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.ToggleShadowRecordCommand.ExecuteAsync(null);

        vm.ShowShadowRecordHint.Should().BeFalse();
        raised.Should().Contain(nameof(AmethystToolViewModel.ShowShadowRecordHint));
        svc.Writes.Should().Equal(("record", true));
    }

    // ── Bindings (WPF fails them silently) ───────────────────────────────

    [Fact]
    public void The_switches_and_hint_bind_members_that_exist()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        string xaml = File.ReadAllText(Path.Combine(
            dir?.FullName ?? throw new DirectoryNotFoundException("LuaToolsGui.sln"),
            "src", "LuaToolsGui", "Views", "ModeView.xaml"));
        int card = xaml.IndexOf("DataContext=\"{Binding Amethyst}\"", StringComparison.Ordinal);
        int cards = xaml.IndexOf("ItemsSource=\"{Binding Cards}\"", StringComparison.Ordinal);
        string markup = xaml[card..cards];

        markup.Should().Contain("Command=\"{Binding ToggleShadowRecordCommand}\"");
        markup.Should().Contain("Command=\"{Binding ToggleShadowAutoMigrateCommand}\"");
        markup.Should().Contain("IsChecked=\"{Binding ShadowRecordEnabled, Mode=OneWay}\"");
        markup.Should().Contain("IsChecked=\"{Binding ShadowAutoMigrateEnabled, Mode=OneWay}\"");
        markup.Should().Contain("Visibility=\"{Binding ShowShadowRecordHint, Converter={StaticResource BoolToVis}}\"");
        markup.Should().Contain("Strings.Amethyst_Shadow_NeedsRecord");
        markup.Split("{Binding DataContext.CanEditAmethystConfig, ElementName=Root}").Length.Should().Be(4,
            "all three config switches share one gate");

        const BindingFlags pub = BindingFlags.Public | BindingFlags.Instance;
        foreach (string name in new[]
                 {
                     "ToggleShadowRecordCommand", "ToggleShadowAutoMigrateCommand", "ShadowRecordEnabled",
                     "ShadowAutoMigrateEnabled", "ShowShadowRecordHint",
                 })
            typeof(AmethystToolViewModel).GetProperty(name, pub).Should().NotBeNull(name);
    }
}
