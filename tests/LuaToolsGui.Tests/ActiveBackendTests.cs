using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The one slot that says which backend owns the proxy DLLs next to <c>steam.exe</c>, and the catalogue
/// that decides which Modes are offered at all.
///
/// <para>
/// Both existed as scattered conditions before, and both got the same bug: the Mode cards answered "am I
/// active?" from <c>settings.SelectedMode</c> while the AmethystTool card answered it from whether its
/// four files happened to be present, so installing one after the other left BOTH showing ACTIVE. These
/// tests pin the property that makes that unrepresentable — one value, so at most one answer.
/// </para>
/// </summary>
public class ActiveBackendTests
{
    // ── Exclusivity ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SomeModeThisBuildNeverHeardOf")]
    public void Nothing_recognisable_selects_nothing(string? persisted)
    {
        ActiveBackendPolicy.Resolve(persisted).Should().Be(ActiveBackend.None);
        ActiveBackendPolicy.ActiveMode(persisted).Should().BeNull();
        ActiveBackendPolicy.IsAmethystTool(persisted).Should().BeFalse();
    }

    [Theory]
    [InlineData(UnlockerMode.SteamTools)]
    [InlineData(UnlockerMode.OpenSteamTools)]
    [InlineData(UnlockerMode.OpenSteamToolsNightly)]
    public void A_mode_holding_the_slot_leaves_AmethystTool_inactive(UnlockerMode mode)
    {
        string persisted = mode.ToString();

        ActiveBackendPolicy.Resolve(persisted).Should().Be(ActiveBackend.Mode);
        ActiveBackendPolicy.ActiveMode(persisted).Should().Be(mode);
        ActiveBackendPolicy.IsAmethystTool(persisted).Should()
            .BeFalse("a Mode and AmethystTool write the same dwmapi.dll — only one can own it");
    }

    [Fact]
    public void AmethystTool_holding_the_slot_leaves_every_mode_inactive()
    {
        string persisted = ActiveBackendPolicy.AmethystToolToken;

        ActiveBackendPolicy.Resolve(persisted).Should().Be(ActiveBackend.AmethystTool);
        ActiveBackendPolicy.IsAmethystTool(persisted).Should().BeTrue();
        ActiveBackendPolicy.ActiveMode(persisted).Should()
            .BeNull("AmethystTool is not an UnlockerMode, and no card may claim ACTIVE beside it");
    }

    [Fact]
    public void The_token_is_matched_case_insensitively()
    {
        // It reaches this code from a JSON file a user can edit by hand.
        ActiveBackendPolicy.Resolve("amethysttool").Should().Be(ActiveBackend.AmethystTool);
        ActiveBackendPolicy.Resolve("AMETHYSTTOOL").Should().Be(ActiveBackend.AmethystTool);
    }

    [Fact]
    public void The_token_is_not_a_mode_name()
    {
        // If it ever collided, every Modes lookup would throw on a mode with no ModeDefinition.
        Enum.GetNames<UnlockerMode>().Should()
            .NotContain(n => n.Equals(ActiveBackendPolicy.AmethystToolToken, StringComparison.OrdinalIgnoreCase));
    }

    // ── Whose files are actually loaded ───────────────────────────────────────
    //
    // Exclusivity above settles who is ACTIVE. This settles the separate question the two cards got wrong
    // in 1.6.2: whether the files a backend left in the Steam root are still the bytes steam.exe loads.
    // dwmapi.dll and xinput1_4.dll are placed by every Mode AND by AmethystTool, so installing either over
    // the other replaces exactly those two and leaves the loser's remaining names sitting there. Presence
    // alone therefore proves nothing, and both cards believed it.

    [Fact]
    public void A_mode_holding_the_slot_means_AmethystTools_leftover_files_are_not_loaded()
    {
        // The AmethystTool card read "up to date, v1.1.0" beside a Mode card holding the ACTIVE badge:
        // AmethystTool.dll and amethysttool.toml were still there, but none of the loaded bytes were its.
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.Mode, ActiveBackend.AmethystTool)
            .Should().BeFalse();
    }

    [Fact]
    public void AmethystTool_holding_the_slot_means_a_modes_leftover_files_are_not_loaded()
    {
        // The mirror defect: every Mode card read as installed beside AmethystTool, because the status
        // paths decide "installed?" from dwmapi.dll, which AmethystTool always leaves present. The card
        // then offered an Update button that would have handed the slot back without saying so.
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.AmethystTool, ActiveBackend.Mode)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(ActiveBackend.Mode)]
    [InlineData(ActiveBackend.AmethystTool)]
    public void The_backend_that_holds_the_slot_owns_what_it_placed(ActiveBackend holder)
    {
        ActiveBackendPolicy.StillOwnsItsFiles(holder, holder).Should().BeTrue();
    }

    [Theory]
    [InlineData(ActiveBackend.None)]
    [InlineData(ActiveBackend.Mode)]
    [InlineData(ActiveBackend.AmethystTool)]
    public void An_unclaimed_slot_leaves_the_files_as_the_best_evidence_there_is(ActiveBackend candidate)
    {
        // None must NOT demote anyone. Nothing has claimed the slot — a fresh or lost settings.json — so
        // the files in the root are all there is to go on, and reading them as "not installed" would hide
        // a working install from its own card.
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.None, candidate).Should().BeTrue();
    }

    [Fact]
    public void Only_a_different_backend_actively_holding_the_slot_is_ever_a_no()
    {
        // Pins the whole truth table, so a fourth ActiveBackend member cannot be added without deciding
        // what it means here. Exactly two of the nine pairs are false, and both are named above.
        var backends = Enum.GetValues<ActiveBackend>();

        foreach (var holder in backends)
            foreach (var candidate in backends)
                ActiveBackendPolicy.StillOwnsItsFiles(holder, candidate)
                    .Should().Be(holder == ActiveBackend.None || holder == candidate,
                        $"holder={holder}, candidate={candidate}");
    }

    // ── settings.json compatibility ───────────────────────────────────────────

    [Fact]
    public void A_settings_file_from_an_older_build_keeps_its_meaning()
    {
        // The field was always a free-form string parsed as an enum name. Nothing about the format moved.
        ActiveBackendPolicy.ActiveMode("OpenSteamTools").Should().Be(UnlockerMode.OpenSteamTools);
        ActiveBackendPolicy.ActiveMode("SteamTools").Should()
            .Be(UnlockerMode.SteamTools, "SteamTools is retired, not deleted — its record must stay reachable");
    }

    [Theory]
    [InlineData("CloudRedirect")]
    [InlineData("2")]
    public void A_CloudRedirect_choice_left_by_an_older_build_selects_nothing(string persisted)
    {
        // CloudRedirect was removed. Its name (or number) can still be in a user's settings.json: it must
        // read as "no backend", never as a mode this build would look up, check or reinstall.
        ActiveBackendPolicy.ActiveMode(persisted).Should().BeNull();
        ActiveBackendPolicy.Resolve(persisted).Should().Be(ActiveBackend.None);
    }

    [Fact]
    public void The_CloudRedirect_member_stays_as_a_tombstone_so_old_values_keep_their_meaning()
    {
        // Deleting it would renumber OpenSteamToolsNightly (3 -> 2) under any record that stored the number.
        ((int)UnlockerMode.CloudRedirect).Should().Be(2);
        ((int)UnlockerMode.OpenSteamToolsNightly).Should().Be(3);
        UnlockerService.AllModes.Should().NotContain(d => d.Mode == UnlockerMode.CloudRedirect,
            "nothing may install, detect or offer it");
    }

    [Theory]
    [InlineData("42")]
    [InlineData("-1")]
    public void A_numeric_value_outside_the_enum_selects_nothing(string persisted) =>
        ActiveBackendPolicy.ActiveMode(persisted).Should()
            .BeNull("Enum.TryParse accepts any number; an undefined one is not a mode");

    // ── Which modes are offered ───────────────────────────────────────────────

    private static ModeDefinition Def(UnlockerMode mode, bool retired = false) =>
        new(mode, mode.ToString(), "desc", ModeKind.Loose, "owner", "repo", null,
            ["dwmapi.dll"], null, HiddenUnlessFile: null, Retired: retired);

    private static readonly ModeDefinition[] Catalogue =
    [
        Def(UnlockerMode.SteamTools, retired: true),
        Def(UnlockerMode.OpenSteamTools),
        Def(UnlockerMode.OpenSteamToolsNightly),
    ];

    [Fact]
    public void A_retired_mode_is_not_offered()
    {
        ModeCatalog.Offered(Catalogue, active: null)
            .Select(d => d.Mode).Should()
            .Equal(UnlockerMode.OpenSteamTools, UnlockerMode.OpenSteamToolsNightly);
    }

    [Fact]
    public void A_retired_mode_that_is_still_active_keeps_its_card()
    {
        // Its files are next to steam.exe right now, and that card is the only route to Uninstall.
        ModeCatalog.Offered(Catalogue, active: UnlockerMode.SteamTools)
            .Select(d => d.Mode).Should().Contain(UnlockerMode.SteamTools);
    }

    [Fact]
    public void Definition_order_is_preserved()
    {
        var reordered = new[] { Def(UnlockerMode.OpenSteamToolsNightly), Def(UnlockerMode.OpenSteamTools) };

        ModeCatalog.Offered(reordered, active: null).Select(d => d.Mode).Should()
            .Equal(UnlockerMode.OpenSteamToolsNightly, UnlockerMode.OpenSteamTools);
    }

    [Fact]
    public void A_definition_is_offered_by_default()
    {
        // Retired has to be opted into: a new mode must never be born hidden.
        Def(UnlockerMode.OpenSteamTools).Retired.Should().BeFalse();
    }

    // ── The real catalogue ────────────────────────────────────────────────────

    [Fact]
    public void SteamTools_is_retired_but_still_defined()
    {
        var steamTools = UnlockerService.AllModes.Single(d => d.Mode == UnlockerMode.SteamTools);

        steamTools.Retired.Should().BeTrue("upstream no longer publishes updates for it");

        // Deleting the definition would orphan every mode-steamtools manifest record (leaving those files
        // un-uninstallable) and would drop the PlaceFiles that stop a still-active SteamTools install
        // having its proxy DLLs removed by something else. See PluginRemovalService.ClaimedByOthers.
        steamTools.PlaceFiles.Should().Contain(["dwmapi.dll", "xinput1_4.dll"]);
        PluginIds.ForMode(UnlockerMode.SteamTools).Should().Be("mode-steamtools");
    }

    [Fact]
    public void The_page_offers_only_the_stable_BetterSteamTools_build()
    {
        ModeCatalog.Offered(UnlockerService.AllModes, active: null)
            .Select(d => d.Mode).Should()
            .Equal(UnlockerMode.OpenSteamTools);
    }

    // The Nightly's dwmapi.dll forwards to itself: Steam 11.34.72.15 and later fail with "Failed to load steamui.dll".

    [Fact]
    public void The_Nightly_is_retired_but_an_active_one_keeps_its_card_and_its_files()
    {
        var nightly = UnlockerService.AllModes.Single(d => d.Mode == UnlockerMode.OpenSteamToolsNightly);

        nightly.Retired.Should().BeTrue();
        ModeCatalog.Offered(UnlockerService.AllModes, active: UnlockerMode.OpenSteamToolsNightly)
            .Should().Contain(nightly, "that card is the only route to Uninstall");
        nightly.PlaceFiles.Should().Contain(["dwmapi.dll", "xinput1_4.dll", "OpenSteamTool.dll"]);
        UnlockerService.AllModes.Single(d => d.Mode == UnlockerMode.OpenSteamTools).Retired.Should().BeFalse();
    }

    [Fact]
    public async Task Installing_the_Nightly_is_refused_before_anything_is_touched()
    {
        // Every dependency is null: reaching Steam, GitHub or the settings would throw.
        var unlocker = new UnlockerService(null!, null!, null!, null!, null!, null!);

        var result = await unlocker.InstallAsync(UnlockerMode.OpenSteamToolsNightly);

        result.Success.Should().BeFalse();
        result.Error.Should().Be(string.Format(
            LuaToolsGui.Resources.Strings.Unlocker_Err_NoLongerAvailable, "BetterSteamTools Nightly"));
    }

    [Theory]
    [InlineData(UnlockerMode.OpenSteamToolsNightly, false)]
    [InlineData(UnlockerMode.OpenSteamTools, true)]
    public void Only_an_offered_mode_reaches_the_confirmation_that_closes_Steam(UnlockerMode mode, bool confirms)
    {
        var toast = new RecordingToast();
        var page = new ModeViewModel(null!, toast, null!, null!, new AmethystToolViewModel(null!, toast));

        page.InstallCommand.Execute(new ModeCardViewModel(mode, "name", "desc"));

        page.IsConfirming.Should().Be(confirms);
        toast.Errors.Should().Be(confirms ? 0 : 1);
    }

    private sealed class RecordingToast : ToastService
    {
        public int Errors { get; private set; }

        public override void Show(string title, string message, bool error = false, TimeSpan? duration = null)
        {
            if (error) Errors++;
        }
    }

    [Fact]
    public void Every_offered_mode_shares_the_proxy_DLLs_AmethystTool_writes()
    {
        // Why the single slot has to exist at all: these are the same two files.
        foreach (var def in ModeCatalog.Offered(UnlockerService.AllModes, active: null))
            def.PlaceFiles.Should().Contain(["dwmapi.dll", "xinput1_4.dll"], def.DisplayName);

        AmethystToolPlan.PayloadFiles.Should().Contain(["dwmapi.dll", "xinput1_4.dll"]);
    }

    // ── Custom (user-managed) mode (#32) ──────────────────────────────────────

    [Theory]
    [InlineData("Custom")]
    [InlineData("custom")]
    [InlineData("CUSTOM")]
    public void Custom_holding_the_slot_is_resolved_and_leaves_modes_and_AmethystTool_inactive(string persisted)
    {
        ActiveBackendPolicy.Resolve(persisted).Should().Be(ActiveBackend.Custom);
        ActiveBackendPolicy.IsCustom(persisted).Should().BeTrue();
        ActiveBackendPolicy.IsAmethystTool(persisted).Should().BeFalse();
        ActiveBackendPolicy.ActiveMode(persisted).Should().BeNull();
    }

    [Fact]
    public void Custom_token_is_not_a_mode_name()
    {
        Enum.GetNames<UnlockerMode>().Should()
            .NotContain(n => n.Equals(ActiveBackendPolicy.CustomToken, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Custom_holding_the_slot_demotes_leftover_Mode_and_AmethystTool_files()
    {
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.Custom, ActiveBackend.Mode).Should().BeFalse();
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.Custom, ActiveBackend.AmethystTool).Should().BeFalse();
        ActiveBackendPolicy.StillOwnsItsFiles(ActiveBackend.Custom, ActiveBackend.Custom).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecoverSelectedMode_preserves_Custom_mode(bool amethystInstalledLocally)
    {
        ActiveBackendPolicy.RecoverSelectedMode(ActiveBackendPolicy.CustomToken, amethystInstalledLocally)
            .Should().Be(ActiveBackendPolicy.CustomToken);
    }

    [Fact]
    public async Task SelectCustomMode_persists_UserManaged_status_without_touching_Steam_DLLs()
    {
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"luatools_custom_{Guid.NewGuid():N}");
        string steamDir = System.IO.Path.Combine(tmp, "Steam");
        string dataDir = System.IO.Path.Combine(tmp, "Data");
        System.IO.Directory.CreateDirectory(steamDir);
        System.IO.Directory.CreateDirectory(dataDir);

        try
        {
            // Seed an existing Steam install with user-placed DLLs and a previously active managed Mode.
            string steamExe = System.IO.Path.Combine(steamDir, "steam.exe");
            string dwmapi = System.IO.Path.Combine(steamDir, "dwmapi.dll");
            string xinput = System.IO.Path.Combine(steamDir, "xinput1_4.dll");
            System.IO.File.WriteAllText(steamExe, "steam");
            System.IO.File.WriteAllText(dwmapi, "user-dwmapi-bytes");
            System.IO.File.WriteAllText(xinput, "user-xinput-bytes");

            var settings = new SettingsService(dataDir) { SteamPathOverride = steamDir };
            settings.SelectedMode = UnlockerMode.OpenSteamTools.ToString();

            var steam = new SteamService(settings);
            var cache = new CacheService(dataDir);
            var manifests = new InstallManifestService(dataDir);
            var unlocker = new UnlockerService(steam, settings, cache, null!, null!, manifests);

            unlocker.ActiveBackend.Should().Be(ActiveBackend.Mode);
            unlocker.IsCustomModeActive.Should().BeFalse();
            unlocker.CustomModeStatus.Should().Be(ModeStatus.NotInstalled);

            // Switch from managed Mode to Custom: persists "Custom", sets UserManaged, leaves DLLs intact.
            unlocker.SelectCustomMode();

            settings.SelectedMode.Should().Be(ActiveBackendPolicy.CustomToken);
            unlocker.ActiveBackend.Should().Be(ActiveBackend.Custom);
            unlocker.SelectedMode.Should().BeNull();
            unlocker.IsCustomModeActive.Should().BeTrue();
            unlocker.CustomModeStatus.Should().Be(ModeStatus.UserManaged);

            // Persisted cleanly across SettingsService reloads.
            var reloaded = new SettingsService(dataDir);
            reloaded.SelectedMode.Should().Be(ActiveBackendPolicy.CustomToken);
            ActiveBackendPolicy.Resolve(reloaded.SelectedMode).Should().Be(ActiveBackend.Custom);

            // Auto-detection must abstain when Custom is active (never overwrites user choice).
            (await unlocker.DetectActiveModeAsync()).Should().BeNull();
            settings.SelectedMode.Should().Be(ActiveBackendPolicy.CustomToken);

            // Steam DLLs untouched on disk.
            System.IO.File.ReadAllText(dwmapi).Should().Be("user-dwmapi-bytes");
            System.IO.File.ReadAllText(xinput).Should().Be("user-xinput-bytes");
        }
        finally
        {
            try { System.IO.Directory.Delete(tmp, recursive: true); } catch (System.IO.IOException) { }
        }
    }

    [Fact]
    public async Task Selecting_Custom_while_DetectActiveModeAsync_is_in_flight_is_never_overwritten()
    {
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"luatools_custom_race_{Guid.NewGuid():N}");
        string steamDir = System.IO.Path.Combine(tmp, "Steam");
        string dataDir = System.IO.Path.Combine(tmp, "Data");
        System.IO.Directory.CreateDirectory(steamDir);
        System.IO.Directory.CreateDirectory(dataDir);

        try
        {
            string steamExe = System.IO.Path.Combine(steamDir, "steam.exe");
            string dwmapi = System.IO.Path.Combine(steamDir, "dwmapi.dll");
            string xinput = System.IO.Path.Combine(steamDir, "xinput1_4.dll");
            System.IO.File.WriteAllText(steamExe, "steam");
            System.IO.File.WriteAllText(dwmapi, "matching-dwmapi");
            System.IO.File.WriteAllText(xinput, "matching-xinput");

            string dwmSha = AssetIntegrity.Sha256OfFile(dwmapi);
            string xinSha = AssetIntegrity.Sha256OfFile(xinput);

            var fetchEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFetch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            string releasesJson = $$"""
                [
                  {
                    "tag_name": "ost-1.0.0",
                    "assets": [
                      { "name": "dwmapi.dll", "browser_download_url": "https://example.com/dwmapi.dll", "digest": "sha256:{{dwmSha}}" },
                      { "name": "xinput1_4.dll", "browser_download_url": "https://example.com/xinput1_4.dll", "digest": "sha256:{{xinSha}}" }
                    ]
                  }
                ]
                """;

            var settings = new SettingsService(dataDir) { SteamPathOverride = steamDir };
            var steam = new SteamService(settings);
            var cache = new CacheService(dataDir);
            var manifests = new InstallManifestService(dataDir);
            var gh = new GithubProxy(new GatedReleaseHandler(fetchEntered, releaseFetch.Task, releasesJson));
            var unlocker = new UnlockerService(steam, settings, cache, gh, null!, manifests);

            // Start DetectActiveModeAsync while ActiveBackend is None:
            var detectTask = unlocker.DetectActiveModeAsync();
            await fetchEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // User selects Custom while detection HTTP fetch is in flight:
            unlocker.SelectCustomMode();
            unlocker.ActiveBackend.Should().Be(ActiveBackend.Custom);

            // Let the in-flight HTTP response return a matching OpenSteamTools release:
            releaseFetch.TrySetResult();
            var detected = await detectTask;

            // Detection must abstain after seeing ActiveBackend != None post-await.
            detected.Should().BeNull();
            settings.SelectedMode.Should().Be(ActiveBackendPolicy.CustomToken);
            unlocker.ActiveBackend.Should().Be(ActiveBackend.Custom);
            unlocker.IsCustomModeActive.Should().BeTrue();
        }
        finally
        {
            try { System.IO.Directory.Delete(tmp, recursive: true); } catch (System.IO.IOException) { }
        }
    }

    private sealed class GatedReleaseHandler(
        TaskCompletionSource entered,
        Task gate,
        string json) : System.Net.Http.HttpMessageHandler
    {
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request, CancellationToken ct)
        {
            entered.TrySetResult();
            await gate.WaitAsync(ct);
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(json),
            };
        }
    }
}
