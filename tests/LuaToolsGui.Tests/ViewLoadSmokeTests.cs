using System.Windows;
using AwesomeAssertions;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Lotes H1-H2: loads the migrated pages and dialogs against the live app resources. A property set to a type it cannot take
/// (FixesView's InfoBar.Message was a ScrollViewer, which throws on load) or a resource key that only fails at
/// runtime passes the text-based tests and the build, and surfaces as a crash on the first visit.
/// Loaded from the COMPILED BAML the exe ships (<see cref="CompiledBaml.LoadView"/>), not from the source: the text
/// parser accepts markup the BAML loader rejects, which is how the 1.9.0 startup crash passed every test.
/// </summary>
[Collection(ThemeHostCollection.Name)]
public class ViewLoadSmokeTests(ThemeHost host)
{
    [Theory]
    [InlineData("HomeView")]
    [InlineData("DownloadView")]
    [InlineData("AddDlcSection")]
    [InlineData("AddOverwriteOverlay")]
    [InlineData("AddSpotlightCard")]
    [InlineData("AddSourcesSection")]
    [InlineData("AddResultBanners")]
    [InlineData("AddLocalPackagesSection")]
    [InlineData("SettingsView")]
    [InlineData("SettingsSteamSection")]
    [InlineData("SettingsBackupsSection")]
    [InlineData("SettingsManifestBackupSection")]
    [InlineData("SettingsAccountSection")]
    [InlineData("SettingsHubcapSection")]
    [InlineData("SettingsNetworkSection")]
    [InlineData("SettingsHealthScanSection")]
    [InlineData("HealthScanOverlay")]
    [InlineData("FixesView")]
    [InlineData("FixesDetailFlyout")]
    [InlineData("FixesMakeFixOverlay")]
    [InlineData("FixesListView")]
    [InlineData("DownloadsView")]
    [InlineData("GamesHubView")]
    [InlineData("ModeView")]
    [InlineData("PluginView")]
    [InlineData("ExtensionsView")]
    [InlineData("AboutView")]
    [InlineData("OnboardingView")]
    [InlineData("ConfirmOverlay")]
    [InlineData("DropZone")]
    [InlineData("LaunchOptionsDialog")]
    [InlineData("LaunchOverridesDialog")]
    [InlineData("SaveBackupDialog")]
    [InlineData("GameCleanupDialog")]
    [InlineData("RemoveGameDialog")]
    [InlineData("ViewModeToggle")]
    [InlineData("ManageListView")]
    [InlineData("BuildsListView")]
    [InlineData("KeyboardShortcutsOverlay")]
    public void The_page_parses_measures_and_arranges_against_the_app_resources(string name)
    {
        host.On(_ =>
        {
            var page = CompiledBaml.LoadView($"Views/{name}.xaml");
            page.Measure(new Size(900, 900));
            page.Arrange(new Rect(0, 0, 900, 900));
            // A Window is sized by its own chrome, not by Measure; for it, parsing is the check.
            if (page is not Window) page.DesiredSize.Height.Should().BeGreaterThan(0);
        });
    }
}
