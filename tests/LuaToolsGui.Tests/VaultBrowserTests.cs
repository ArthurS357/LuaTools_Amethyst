using System.IO;
using System.Windows;
using System.Windows.Controls;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>1.11.0 Feature 1: the Vault tab of the Games hub (offline manifest vault browser).</summary>
[Collection(ThemeHostCollection.Name)]
public sealed class VaultBrowserTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "luatools-vault-browser", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("", VaultFilter.All, true)]
    [InlineData("alp", VaultFilter.All, true)]
    [InlineData("ALPHA", VaultFilter.All, true)]
    [InlineData("99998", VaultFilter.All, true)]
    [InlineData("beta", VaultFilter.All, false)]
    [InlineData("", VaultFilter.Archived, true)]
    [InlineData("", VaultFilter.Complete, false)]
    [InlineData("", VaultFilter.LuaOnly, true)]
    public void Filter_matches_name_or_appid_inside_the_selected_box(string query, VaultFilter filter, bool expected) =>
        VaultBrowserViewModel.Matches("Alpha Game", 999_981, archived: true, complete: false, query, filter).Should().Be(expected);

    [Fact]
    public void Filter_boxes_split_installed_from_archived_and_complete_from_lua_only()
    {
        VaultBrowserViewModel.Matches("X", 1, archived: false, complete: true, "", VaultFilter.Archived).Should().BeFalse();
        VaultBrowserViewModel.Matches("X", 1, archived: false, complete: true, "", VaultFilter.Complete).Should().BeTrue();
        VaultBrowserViewModel.Matches("X", 1, archived: false, complete: true, "", VaultFilter.LuaOnly).Should().BeFalse();
        Enum.GetValues<VaultFilter>().Should().Equal(VaultFilter.All, VaultFilter.Archived, VaultFilter.Complete, VaultFilter.LuaOnly);
    }

    [Fact]
    public async Task Vault_off_reads_as_not_configured_and_lists_nothing()
    {
        using var box = new Ui111.Sandbox(_root, vaultOn: false);
        var vm = new VaultBrowserViewModel(box.Backups, box.Installer, box.AppList);

        await vm.LoadAsync();

        vm.IsConfigured.Should().BeFalse();
        vm.ShowNotConfigured.Should().BeTrue();
        vm.ShowEmpty.Should().BeFalse();
        vm.Rows.Should().BeEmpty();
        new VaultBrowserViewModel().ShowNotConfigured.Should().BeTrue("no service at all is the same as off");
    }

    [Fact]
    public async Task Vault_lists_every_package_marks_archived_ones_and_filters_them()
    {
        using var box = new Ui111.Sandbox(_root);
        box.Vaulted(999_981, "Alpha Game");
        box.Vaulted(999_982, "Beta Game");
        File.WriteAllText(Path.Combine(box.PlugDir, "999982.lua"), "addappid(999982)\n");
        var vm = new VaultBrowserViewModel(box.Backups, box.Installer, box.AppList);

        await vm.LoadAsync();

        vm.IsConfigured.Should().BeTrue();
        vm.TotalCount.Should().Be(2);
        vm.ArchivedCount.Should().Be(1);
        vm.Rows.Select(r => r.Name).Should().Equal("Alpha Game", "Beta Game");
        vm.Rows.Single(r => r.AppId == 999_981).IsArchived.Should().BeTrue("not in stplug-in any more");
        vm.Rows.Single(r => r.AppId == 999_982).StateLabel.Should().Be(Strings.Vault_State_Installed);
        vm.Rows.Should().OnlyContain(r => r.KindLabel == Strings.Add_Local_Kind_LuaOnly);

        vm.IsArchivedFilter = true;
        vm.Rows.Select(r => r.AppId).Should().Equal(999_981);
        vm.IsCompleteFilter = true;
        vm.ShowNoMatches.Should().BeTrue();
        vm.IsLuaOnlyFilter = true;
        vm.Rows.Should().HaveCount(2);
        vm.IsAllFilter = true;
        vm.SearchText = "999982";
        vm.Rows.Select(r => r.Name).Should().Equal("Beta Game");
        vm.SummaryText.Should().Contain("1").And.Contain("2");
    }

    [Fact]
    public async Task Reinstall_restores_an_archived_game_without_asking_and_asks_before_replacing_an_installed_one()
    {
        using var box = new Ui111.Sandbox(_root);
        box.Vaulted(999_983, "Archived Game");
        box.Vaulted(999_984, "Installed Game");
        string installed = Path.Combine(box.PlugDir, "999984.lua");
        File.WriteAllText(installed, "addappid(999984)\n-- edited locally\n");
        var asked = new List<ConfirmRequest>();
        bool answer = false;
        var vm = new VaultBrowserViewModel(box.Backups, box.Installer, box.AppList)
        {
            Confirm = r => { asked.Add(r); return answer; },
        };
        long? fired = null;
        box.Installer.Installed += id => fired = id;
        await vm.LoadAsync();

        await vm.Rows.Single(r => r.AppId == 999_983).ReinstallCommand.ExecuteAsync(null);

        asked.Should().BeEmpty("nothing installed: nothing to overwrite");
        File.Exists(Path.Combine(box.PlugDir, "999983.lua")).Should().BeTrue();
        fired.Should().Be(999_983, "the restore goes through LuaInstaller, so Home and Manage refresh");
        vm.StatusFailed.Should().BeFalse();
        vm.ArchivedCount.Should().Be(0, "the list is re-read after a reinstall");

        await vm.Rows.Single(r => r.AppId == 999_984).ReinstallCommand.ExecuteAsync(null);
        asked.Should().ContainSingle().Which.Body.Should().Contain("Installed Game");
        File.ReadAllText(installed).Should().Contain("edited locally", "declined: the installed lua stays");

        answer = true;
        await vm.Rows.Single(r => r.AppId == 999_984).ReinstallCommand.ExecuteAsync(null);
        File.ReadAllText(installed).Should().NotContain("edited locally", "confirmed: the vault copy replaced it");
    }

    [Fact]
    public void VaultView_loads_from_compiled_baml_fits_760x560_and_keeps_AA_contrast_on_every_palette()
    {
        var originalMotion = Motion.AnimationsEnabledProvider;
        Window? window = null;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var compiled = CompiledBaml.LoadView("Views/VaultView.xaml");
                compiled.Measure(new Size(760, 560));
                compiled.DesiredSize.Height.Should().BeGreaterThan(0);

                var vm = new VaultBrowserViewModel();
                var view = new VaultView(vm);
                window = Ui111.Offscreen(view, 760, 560);
                window.Show();
                // Loaded starts LoadAsync, which reads the index on the thread pool: pumping the dispatcher alone
                // does not wait for it, and every empty state stays collapsed while it runs.
                SpinWait.SpinUntil(() => { Ui111.Pump(window); return !vm.IsLoading; }, TimeSpan.FromSeconds(10))
                    .Should().BeTrue("the vault must finish loading");
                view.NotConfiguredState.IsVisible.Should().BeTrue();
                view.VaultList.IsVisible.Should().BeFalse();
                view.FilterBar.ActualWidth.Should().BeLessThanOrEqualTo(760);
                ((Panel)view.FilterAll.Parent).Children.Cast<RadioButton>().Select(r => r.Name)
                    .Should().Equal("FilterAll", "FilterArchived", "FilterComplete", "FilterLuaOnly");

                foreach (var palette in AccentPalette.All)
                {
                    LuaToolsGui.App.ApplyAccentPalette(palette);
                    Ui111.Pump(window);
                    Ui111.TextContrast("TextPrimaryBrush", "SurfaceBaseBrush", "SurfaceGhostBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                    Ui111.TextContrast("TextSecondaryBrush", "SurfaceBaseBrush", "SurfaceGhostBrush", "SurfaceTintBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                    Ui111.TextContrast("TextMutedBrush", "SurfaceBaseBrush", "SurfaceGhostBrush", "SurfaceTintBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                    Ui111.TextContrast("WarningSoftBrush", "SurfaceBaseBrush", "SurfaceGhostBrush", "WarningTintBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                    Ui111.TextContrast("SuccessTextBrush", "SurfaceBaseBrush", "SurfaceGhostBrush", "SuccessTintBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                    Ui111.TextContrast("DangerBrush", "SurfaceBaseBrush").Should().BeGreaterThanOrEqualTo(4.5, palette.Id);
                }
            });
        }
        finally
        {
            host.On(_ =>
            {
                LuaToolsGui.App.ApplyAccentPalette(AccentPalette.Amethyst);
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
        }
    }

    [Fact]
    public void GamesHub_vault_tab_is_fourth_and_names_the_compact_header()
    {
        var hub = new GamesHubViewModel();
        Enum.GetValues<GamesTab>().Should().Equal(GamesTab.Add, GamesTab.Manage, GamesTab.Downloads, GamesTab.Vault);
        hub.IsVaultTab = true;
        hub.SelectedTab.Should().Be(GamesTab.Vault);
        hub.IsAddTab.Should().BeFalse();
        hub.CompactHeaderText.Should().Be($"{Strings.Nav_Games} · {Strings.Nav_Vault}");
        hub.ActiveDownloadsCount = 2;
        hub.CompactHeaderText.Should().Be($"{Strings.Nav_Games} · {Strings.Nav_Vault} · {Strings.Nav_Downloads} · 2");
    }

    [Fact]
    public async Task Reinstall_missing_zip_sets_StatusFailed_and_valid_restore_clears_it()
    {
        using var box = new Ui111.Sandbox(_root);
        box.Vaulted(999_985, "Flaky Game");
        var vm = new VaultBrowserViewModel(box.Backups, box.Installer, box.AppList);
        await vm.LoadAsync();

        foreach (string zip in Directory.GetFiles(Path.Combine(box.BackupDir, "999985"), "*.zip"))
            File.Delete(zip);

        await vm.Rows.Single().ReinstallCommand.ExecuteAsync(null);
        vm.StatusFailed.Should().BeTrue();
        File.Exists(Path.Combine(box.PlugDir, "999985.lua")).Should().BeFalse();

        box.Vaulted(999_985, "Flaky Game");
        await vm.Rows.Single().ReinstallCommand.ExecuteAsync(null);
        vm.StatusFailed.Should().BeFalse();
        File.Exists(Path.Combine(box.PlugDir, "999985.lua")).Should().BeTrue();
    }
}
