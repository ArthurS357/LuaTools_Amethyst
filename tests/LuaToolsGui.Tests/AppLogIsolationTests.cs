using System.IO;
using System.Net.Http;
using AwesomeAssertions;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class AppLogIsolationTests
{
    [Fact]
    public void The_suite_keeps_its_app_data_in_temp_not_in_the_users_AppData()
    {
        string real = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDataMigrator.CurrentFolderName);
        string legacy = AppDataMigrator.LegacyDirectory;

        foreach (string path in new[] { AppLog.FilePath, SettingsService.DefaultDirectory, SettingsService.DefaultSaveBackupFolder })
        {
            path.Should().StartWith(TestLogRedirect.Dir);
            path.Should().NotStartWith(real);
            path.Should().NotStartWith(legacy);
        }
    }

    [Fact]
    public async Task The_suite_cannot_reach_the_network()
    {
        // The production handler, as LuaToolsApiClient builds it. "invalid" never resolves, so this stays
        // harmless even if the block were gone.
        using var http = new HttpClient(DnsFallbackHttpHandler.CreateDefault(session: new DnsFallbackSession()));

        using var response = await http.GetAsync("http://example.invalid/");

        response.ReasonPhrase.Should().Be("The test suite is offline");
    }

    [Fact]
    public void A_logged_line_lands_in_the_redirected_file()
    {
        string marker = "isolation-" + Guid.NewGuid().ToString("N");

        AppLog.Log(marker);

        TestLogRedirect.ReadLog().Should().Contain(marker);
    }
}
